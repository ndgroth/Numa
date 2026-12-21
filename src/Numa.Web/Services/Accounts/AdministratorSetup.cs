using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace Numa.Web.Services;

internal static class AdministratorSetup
{
    internal static async Task CreateAsync(IServiceProvider services, IWebHostEnvironment environment, string email)
    {
        email = email.Trim().ToLowerInvariant();
        if (!MailAddress.TryCreate(email,out var address) || address.Address != email || email.Length > 254)
            throw new ArgumentException("Supply an administrator email address.");
        var id = Guid.NewGuid().ToString("N");
        var hasher = services.GetRequiredService<IPasswordHasher<string>>();
        var store = services.GetRequiredService<PostgresReadingStore>();
        if (!environment.IsDevelopment())
        {
            if (!Console.IsInputRedirected)
                throw new InvalidOperationException("Pipe the administrator password from the deployment secret manager on standard input.");
            var secret = await ReadSecretAsync(Console.In);
            await store.CreateAdministratorAsync(id, "Numa Administrator", email, "FR", hasher.HashPassword(id, secret));
            Console.WriteLine("Administrator created.");
            return;
        }
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
        var hash = hasher.HashPassword(id,password);
        var root = NumaLocalConnection.SolutionRoot(environment.ContentRootPath);
        var folder = Directory.CreateDirectory(Path.Combine(root,"local","credentials"));
        var file = Path.Combine(folder.FullName,"numa-administrator-sign-in.txt");
        await using var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try
        {
            await using var writer = new StreamWriter(output,leaveOpen:true);
            await writer.WriteLineAsync(email);
            await writer.WriteLineAsync(password);
            await writer.FlushAsync();
            await store.CreateAdministratorAsync(id,"Numa Administrator",email,"FR",hash);
        }
        catch
        {
            await output.DisposeAsync();
            File.Delete(file);
            throw;
        }
        Console.WriteLine($"Administrator sign-in saved in {file}");
    }

    internal static async Task<string> ReadSecretAsync(TextReader input)
    {
        var buffer = new char[131]; // 128 characters, optional CRLF and one overflow character
        var count = await input.ReadBlockAsync(buffer.AsMemory());
        var length = count;
        if (length > 0 && buffer[length - 1] == '\n')
        {
            length--;
            if (length > 0 && buffer[length - 1] == '\r') length--;
        }
        var password = new string(buffer, 0, length);
        Array.Clear(buffer);
        if (password.Length is < 12 or > 128 || password.Any(char.IsControl) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Supply one administrator password of 12 to 128 characters.");
        return password;
    }
}
