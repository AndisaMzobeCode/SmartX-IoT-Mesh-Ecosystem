using System.Security.Cryptography;

namespace SmartX.Api.Services;


// Encrypts uploaded device config / log / photo files at rest using AES-256.
 
public class FileEncryptionService
{
    private readonly byte[] _key;

    public FileEncryptionService(IConfiguration configuration)
    {
        var secret = configuration["SmartX:FileEncryptionSecret"] ?? "SmartX-Default-Dev-Secret-Change-Me!";
        _key = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret));
    }

    public async Task EncryptToFileAsync(Stream input, string destinationPath, CancellationToken ct = default)
    {
        using var aes = Aes.Create();
        aes.Key = _key;
        aes.GenerateIV();

        await using var outputStream = File.Create(destinationPath);
        
        await outputStream.WriteAsync(aes.IV, ct);

        await using var cryptoStream = new CryptoStream(outputStream, aes.CreateEncryptor(), CryptoStreamMode.Write);
        await input.CopyToAsync(cryptoStream, ct);
    }

    public async Task<Stream> DecryptFromFileAsync(string sourcePath, CancellationToken ct = default)
    {
        var fileBytes = await File.ReadAllBytesAsync(sourcePath, ct);
        using var aes = Aes.Create();
        aes.Key = _key;

        var iv = fileBytes[..16];
        var cipherText = fileBytes[16..];
        aes.IV = iv;

        var output = new MemoryStream();
        await using (var cryptoStream = new CryptoStream(new MemoryStream(cipherText), aes.CreateDecryptor(), CryptoStreamMode.Read))
        {
            await cryptoStream.CopyToAsync(output, ct);
        }
        output.Position = 0;
        return output;
    }
}
