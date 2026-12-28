using Numa.BookStudio;

namespace Numa.Checks;

internal static class EditorialAllowanceChecks
{
    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-editorial-allowance-");
        try
        {
            var folder=root.FullName;
            const string manuscript="book/article:1";
            EditorialAllowance Open(decimal usd=0.1m,int calls=100) => new(folder,manuscript,usd,calls);
            var attempts=await Task.WhenAll(Enumerable.Range(0,32).Select(_=>Open().ReserveAsync(0.01m,default)));
            Check.That(attempts.Count(accepted=>accepted)==10 &&
                await Open().UsageAsync(default)==new EditorialUsage(0.1m,10,false) &&
                !await Open().ReserveAsync(0.000001m,default),
                "independent allowance instances share an atomic cap across restart and concurrent first use");
            Check.That(!await Open(0.09m).ReserveAsync(0.001m,default) &&
                await Open(0.09m).UsageAsync(default)==new EditorialUsage(0.1m,10,false) &&
                !await Open(1m,10).ReserveAsync(0.000001m,default) &&
                await Open(1m,11).ReserveAsync(0.000001m,default) &&
                await Open(1m,11).UsageAsync(default)==new EditorialUsage(0.100001m,11,false),
                "tighter limits retain attempted charges and the request limit binds independently");

            var other=new EditorialAllowance(folder,"another/book",1m,2);
            Check.That(await other.UsageAsync(default)==new EditorialUsage(0,0,true) &&
                !await other.ReserveAsync(0,default) && !await other.ReserveAsync(-1,default) &&
                !await other.ReserveAsync(decimal.MaxValue,default) &&
                !await new EditorialAllowance(folder,"another/book",0,2).ReserveAsync(0.01m,default) &&
                !await new EditorialAllowance(folder,"another/book",1m,0).ReserveAsync(0.01m,default),
                "invalid reservations consume nothing and book identifiers cannot supply paths");
            await Check.ThrowsAsync<OperationCanceledException>(()=>other.ReserveAsync(0.5m,new(true)),
                "cancellation before a reservation is propagated");
            Check.That(await other.UsageAsync(default)==new EditorialUsage(0,0,true) &&
                await other.ReserveAsync(0.25m,default) && await other.ReserveAsync(0.75m,default) &&
                !await other.ReserveAsync(0.01m,default),
                "a different source has an independent allowance and exact equality is permitted");
            var sha=new string('a',64);
            Check.That(await new EditorialAllowance(folder,sha,1m,1).ReserveAsync(0.1m,default) &&
                !await new EditorialAllowance(folder,sha.ToUpperInvariant(),1m,1).ReserveAsync(0.1m,default),
                "different casing of the same source digest cannot reopen the allowance");

            await CheckDamagedAsync(Path.Combine(folder,"damaged"));
            if (OperatingSystem.IsWindows()) await BriefLockAsync(Path.Combine(folder,"watcher"));
            Console.WriteLine("Passed durable editorial reservations, concurrent limits, cancellation and damaged state.");
        }
        finally { root.Delete(true); }
    }

    private static async Task BriefLockAsync(string folder)
    {
        var allowance=new EditorialAllowance(folder,"a different manuscript",1m,2);
        Check.That(await allowance.ReserveAsync(0.25m,default),"first editorial reservation");
        var path=Directory.EnumerateFiles(folder,"*.json",SearchOption.AllDirectories).Single();
        Task<bool> waiting;
        using (var watcher=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            waiting=allowance.ReserveAsync(0.75m,default);
            await Task.Delay(100);
            Check.That(!waiting.IsCompleted,"only the pending rename waits for the file watcher");
        }
        Check.That(await waiting && await allowance.UsageAsync(default)==new EditorialUsage(1m,2,false) &&
            !await allowance.ReserveAsync(0.01m,default),
            "a temporary lock neither loses nor repeats a charge, even at the exact limit");
    }

    private static async Task CheckDamagedAsync(string folder)
    {
        EditorialAllowance Open() => new(folder,"manuscript",1m,10);
        Check.That(await Open().ReserveAsync(0.25m,default),"the initial reservation succeeds");
        var path=Directory.EnumerateFiles(folder,"*.json",SearchOption.AllDirectories).Single();
        var marker=Directory.EnumerateFiles(folder,"*.lock",SearchOption.AllDirectories).Single();
        File.Delete(marker);
        Check.That(await Open().UsageAsync(default)==new EditorialUsage(0.25m,1,true),
            "a retained revision reads existing totals when the lock file must be recreated");
        using (var locked=new FileStream(marker,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        using (var stop=new CancellationTokenSource())
        {
            var waiting=Open().ReserveAsync(0.1m,stop.Token);
            stop.Cancel();
            await Check.ThrowsAsync<OperationCanceledException>(()=>waiting,"a blocked reservation can be cancelled");
        }
        Check.That(await Open().UsageAsync(default)==new EditorialUsage(0.25m,1,true),
            "cancelling while waiting for the lease does not consume any budget");
        var original=await File.ReadAllTextAsync(path);
        foreach (var damaged in new[] { "{",new string('x',1025),original.Replace("\"version\":1","\"version\":2"),
            original.Replace("\"calls\":1","\"calls\":-1"),original.Replace("\"reservedUsd\":0.25","\"reservedUsd\":0"),
            original.Replace("\"source\":\"","\"source\":\"other-"),original.Replace("\"calls\":1","\"calls\":1,\"calls\":1") })
        {
            await File.WriteAllTextAsync(path,damaged);
            Check.That(!await Open().ReserveAsync(0.01m,default) &&
                !(await Open().UsageAsync(default)).Available && await File.ReadAllTextAsync(path)==damaged,
                "unreadable, unsupported, duplicated or mismatched totals cannot be silently reset");
        }
        File.Delete(path);
        Check.That(!await Open().ReserveAsync(0.01m,default) && !File.Exists(path),
            "a lost ledger cannot be treated as a fresh source");
    }
}
