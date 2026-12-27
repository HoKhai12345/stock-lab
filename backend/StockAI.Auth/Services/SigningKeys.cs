using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace StockAI.Auth.Services;

/// <summary>
/// Khoá RSA ký JWT. Khoá bí mật chỉ nằm ở service auth (file PEM, tự tạo lần đầu);
/// các service khác chỉ lấy khoá công khai qua JWKS để kiểm tra token.
/// </summary>
public sealed class SigningKeys
{
    public RsaSecurityKey Private { get; }
    public RsaSecurityKey Public { get; }
    public string KeyId { get; }

    public SigningKeys(IConfiguration config, IHostEnvironment env, ILogger<SigningKeys> log)
    {
        var path = config["Auth:KeyPath"] ?? "keys/signing.pem";
        if (!Path.IsPathRooted(path)) path = Path.Combine(env.ContentRootPath, path);

        var rsa = RSA.Create();
        if (File.Exists(path))
        {
            rsa.ImportFromPem(File.ReadAllText(path));
        }
        else
        {
            rsa = RSA.Create(2048);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            log.LogWarning("Đã tạo khoá ký JWT mới tại {Path}. Mọi phiên đăng nhập cũ phải đăng nhập lại.", path);
        }

        var pub = rsa.ExportParameters(false);
        KeyId = Base64UrlEncoder.Encode(SHA256.HashData(pub.Modulus!)[..12]);
        Private = new RsaSecurityKey(rsa) { KeyId = KeyId };
        Public = new RsaSecurityKey(pub) { KeyId = KeyId };
    }

    public object Jwks()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(Public);
        return new
        {
            keys = new[]
            {
                new { kty = jwk.Kty, use = "sig", alg = SecurityAlgorithms.RsaSha256, kid = KeyId, n = jwk.N, e = jwk.E },
            },
        };
    }
}
