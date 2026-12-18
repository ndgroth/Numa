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
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
        var hash = services.GetRequiredService<IPasswordHasher<string>>().HashPassword(id,password);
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
            await services.GetRequiredService<PostgresReadingStore>()
                .CreateAdministratorAsync(id,"Numa Administrator",email,"FR",hash);
        }
        catch
        {
            await output.DisposeAsync();
            File.Delete(file);
            throw;
        }
        Console.WriteLine($"Administrator sign-in saved in {file}");
    }
}
