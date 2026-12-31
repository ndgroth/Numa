using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace Numa.Web.Services;

public static partial class LlamaServer
{
    // The launcher records the effective preset, including hardware limits.
    // A settings change only applies once that preset is actually running.
    internal sealed record WorkerPlan(int Maximum,string? Reader,string? Predictive,int Slots)
    {
        private string Role(string kind,string alias)=>kind=="chat" && alias==Predictive ? "predictive" : kind;

        internal bool Conflicts(string kind,string alias,string otherKind,string otherAlias) =>
            Maximum==1 || Role(kind,alias)==Role(otherKind,otherAlias);
    }

    internal static WorkerPlan ReadPlan(JsonElement owner)
    {
        var maximum=Count(owner,"maxModels");
        var slots=Count(owner,"parallel");
        var reader=Text(owner,"reader");
        var predictive=Text(owner,"predictive");
        if (maximum is not (>=1 and <=8) || slots is not (>=1 and <=8) ||
            !string.IsNullOrEmpty(reader) && !Valid(reader) ||
            !string.IsNullOrEmpty(predictive) && (!Valid(predictive) || predictive==reader || maximum<3))
            throw new InvalidDataException("Invalid llama.cpp worker plan.");
        return new(maximum.Value,reader,string.IsNullOrEmpty(predictive) ? null : predictive,slots.Value);
    }

    public static int ManagedSlots(IConfiguration config,string? model=null)
    {
        var plan=CurrentPlan(config);
        model??=Model(config,"Reader",config["Numa:Ai:LocalModels:Reader"]??plan?.Reader);
        return plan!=null && !string.IsNullOrEmpty(model) && Alias(model)==plan.Reader ? plan.Slots : 1;
    }

    public static string? PredictiveModel(IConfiguration config)=>CurrentPlan(config)?.Predictive;

    private static WorkerPlan? CurrentPlan(IConfiguration config)
    {
        try { return VerifyRouter(Paths(config)); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or
            InvalidDataException or JsonException or ArgumentException or NotSupportedException) { return null; }
    }

    private static WorkerPlan VerifyRouter(Endpoint endpoint)
    {
        const StringComparison comparison=StringComparison.OrdinalIgnoreCase;
        var marker=new FileInfo(Path.Combine(endpoint.Runtime,"numa-router.json"));
        if (!OperatingSystem.IsWindows() || !marker.Exists || marker is not {Length:>0 and <=32768,LinkTarget:null})
            throw new InvalidDataException("Start the bundled Numa model router first.");
        NumaDataPaths.CheckAncestors(endpoint.Runtime);
        var bytes=File.ReadAllBytes(marker.FullName);
        using var record=JsonDocument.Parse(bytes,Strict);
        var owner=record.RootElement;
        var project=Text(owner,"project");
        if (Number(owner,"version")!=1 || Number(owner,"port")!=Address.Port ||
            !string.Equals(Text(owner,"data"),Directory.GetParent(endpoint.Runtime)?.Parent?.FullName,comparison) ||
            string.IsNullOrWhiteSpace(project) || !Path.IsPathFullyQualified(project) ||
            project.StartsWith(@"\\",StringComparison.Ordinal) ||
            Count(owner,"process") is not int pid || pid<1 ||
            !long.TryParse(Text(owner,"started"),out var started) ||
            Text(owner,"binary") is not { Length:64 } digest)
            throw new InvalidDataException("Invalid Numa model router record.");

        var path=Path.Combine(project,"dependencies","llama.cpp","win-x64","llama-server.exe");
        if (!string.Equals(path,Text(owner,"server"),comparison) ||
            !string.Equals(path,Path.GetFullPath(path),comparison))
            throw new InvalidDataException("The selected model server is outside Numa's bundle.");
        NumaDataPaths.CheckAncestors(path);
        // The data directory contains a discovery pointer. The launcher's
        // independent ownership record must describe this same generation.
        var ownerFile=new FileInfo(Path.Combine(project,"local","supervision","llama-owner.json"));
        if (!ownerFile.Exists || ownerFile.Length!=bytes.Length || ownerFile.LinkTarget!=null ||
            !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(ownerFile.FullName)))
            throw new InvalidDataException("The Numa router ownership record has changed.");
        try
        {
            using var process=Process.GetProcessById(pid);
            if (process.StartTime.ToUniversalTime().Ticks!=started ||
                !string.Equals(process.MainModule?.FileName,path,comparison) ||
                !OwnsListener(pid,Address.Port) || process.HasExited)
                throw new InvalidDataException("The local port does not belong to Numa's model router.");
            using var executable=File.OpenRead(path);
            if (executable.Length is <=0 or >32*1024*1024 ||
                !Convert.ToHexString(SHA256.HashData(executable)).Equals(digest,comparison))
                throw new InvalidDataException("The bundled model server has changed.");
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException or
            UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("Unable to verify the local model router.",ex);
        }
        return ReadPlan(owner);
    }

    // A valid process alone is insufficient during restarts. Confirm Windows
    // still routes this exact IPv4 loopback listener to the same PID before
    // attaching the private key to any managed request.
    [DllImport("iphlpapi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedTcpTable([Out] byte[] table,ref int size,int order,int family,int type,int reserved);

    private static bool OwnsListener(int pid,int port)
    {
        const int ipv4=2,ownerPidListeners=3,rowBytes=6*sizeof(int);
        const uint insufficientBuffer=122;
        var size=4096;
        for (var attempt=0;attempt<3 && size is >=4 and <=1048576;attempt++)
        {
            var buffer=new byte[size];
            var status=GetExtendedTcpTable(buffer,ref size,0,ipv4,ownerPidListeners,0);
            if (status==insufficientBuffer) continue;
            if (status!=0) return false;
            var count=BitConverter.ToInt32(buffer);
            if (count<1 || count>(buffer.Length-4)/rowBytes) return false;
            var matched=false;
            for (var i=0;i<count;i++)
            {
                var row=buffer.AsSpan(4+i*rowBytes,rowBytes);
                if (BinaryPrimitives.ReadUInt16BigEndian(row[8..])!=port) continue;
                if (matched || BinaryPrimitives.ReadUInt32BigEndian(row[4..])!=0x7f000001 ||
                    BitConverter.ToInt32(row[20..])!=pid) return false;
                matched=true;
            }
            return matched;
        }
        return false;
    }
}
