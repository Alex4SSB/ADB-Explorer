using System.Security.Cryptography.X509Certificates;

namespace ADB_Explorer.Services;

public static class Security
{
    /// <summary>
    /// Verifies that the specified file has a valid Authenticode signature issued to Google LLC.
    /// </summary>
    /// <remarks>
    /// Uses WinVerifyTrust to check signature integrity, certificate chain trust (offline, no revocation check),
    /// and the certificate's owner.
    /// </remarks>
    public static bool VerifyAuthenticode(string filePath, string owner)
    {
        try
        {
            if (!NativeMethods.WinTrust.VerifyEmbeddedSignature(filePath))
                return false;

            // CreateFromSignedFile extracts the embedded Authenticode signer cert from a signed
            // PE file; X509CertificateLoader (the SYSLIB0057 replacement) only loads PEM/DER/PFX
            // data and has no equivalent for that, so there's no non-obsolete API to switch to.
#pragma warning disable SYSLIB0057
            using var cert = X509Certificate2.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057

            return cert.Subject.Contains($"O={owner}", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Verifies <paramref name="candidatePath"/> has a valid Authenticode signature whose
    /// certificate thumbprint matches <paramref name="referencePath"/>.
    /// </summary>
    public static bool VerifyAuthenticodeMatches(string referencePath, string candidatePath)
    {
        try
        {
            if (!NativeMethods.WinTrust.VerifyEmbeddedSignature(referencePath)
                || !NativeMethods.WinTrust.VerifyEmbeddedSignature(candidatePath))
            {
                return false;
            }

            // Same rationale as VerifyAuthenticode above: no SYSLIB0057-compliant API extracts a
            // signer cert from a signed PE file.
#pragma warning disable SYSLIB0057
            using var referenceCert = X509Certificate.CreateFromSignedFile(referencePath);
            using var candidateCert = X509Certificate.CreateFromSignedFile(candidatePath);
#pragma warning restore SYSLIB0057

            return string.Equals(
                referenceCert.GetCertHashString(),
                candidateCert.GetCertHashString(),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string CalculateWindowsFileHash(string path, bool useSHA = false)
    {
        try
        {
            using StreamReader reader = new(path);
            return CalculateWindowsFileHash(reader.BaseStream, useSHA);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Calculates the cryptographic hash of the specified file stream using either the MD5 or SHA256 algorithm.
    /// </summary>
    /// <remarks>SHA256 provides a stronger hash than MD5 and is recommended for security-sensitive scenarios.
    /// The stream must not be modified during the hashing process.</remarks>
    /// <param name="file">A readable stream positioned at the beginning of the file to compute the hash for.</param>
    /// <param name="useSHA">Specifies whether to use the SHA256 algorithm. If <see langword="true"/>, SHA256 is used; otherwise, MD5 is
    /// used.</param>
    /// <returns>A hexadecimal *UPPERCASE* string representation of the computed hash value.</returns>
    public static string CalculateWindowsFileHash(Stream file, bool useSHA = false)
    {
        var hash = useSHA
            ? SHA256.HashData(file)
            : MD5.HashData(file);

        return Convert.ToHexString(hash);
    }

    public static string CalculateHexStringHash(string str)
    {
        var hash = MD5.HashData(Convert.FromHexString(str));
        return Convert.ToHexString(hash);
    }
}
