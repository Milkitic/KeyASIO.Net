using System.Diagnostics.CodeAnalysis;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace KeyAsio.Secrets;

public static class VerifyUtils
{
    private static readonly Lazy<bool> OfficialBuild = new(VerifyEntryPoint);

    public static bool IsOfficialBuildUnsafe() => OfficialBuild.Value;

    [UnconditionalSuppressMessage("SingleFile", "IL3000",
        Justification = "A bundled entry assembly has an empty Location. The signature is on the executable in that case.")]
    private static bool VerifyEntryPoint()
    {
        var path = Assembly.GetEntryAssembly()?.Location;
        if (string.IsNullOrEmpty(path)) path = Environment.ProcessPath;
        return !string.IsNullOrEmpty(path) && VerifyFile(path);
    }

    public static bool VerifyFile(string path)
    {
        if (string.IsNullOrEmpty(global::Secrets.OfficialPublicKey)) return false;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(global::Secrets.OfficialPublicKey);
            using var file = File.OpenRead(path);

            // Signer.ps1 appends a fixed marker and one Base64-encoded RSA signature.
            var marker = "KEYASIO-SIG-FD452153-5573-41BD-AB59-B4F324297128:"u8;
            int signatureLength = ((rsa.KeySize / 8 + 2) / 3) * 4;
            long contentLength = file.Length - marker.Length - signatureLength;
            if (contentLength <= 0) return false;

            file.Position = contentLength;
            var tail = new byte[marker.Length + signatureLength];
            file.ReadExactly(tail);
            if (!tail.AsSpan().StartsWith(marker)) return false;
            var signature = Convert.FromBase64String(Encoding.ASCII.GetString(tail, marker.Length, signatureLength));

            // Verify just the signed prefix without allocating a copy of the whole bundle.
            using var mapping = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read,
                HandleInheritability.None, leaveOpen: true);
            using var content = mapping.CreateViewStream(0, contentLength, MemoryMappedFileAccess.Read);
            return rsa.VerifyData(content, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }
}
