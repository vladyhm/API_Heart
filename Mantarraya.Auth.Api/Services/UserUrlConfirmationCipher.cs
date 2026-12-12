using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Mantarraya.Auth.Api.Services
{
    public sealed class UserUrlConfirmationCipher
    {
        private readonly byte[] _key;

        public UserUrlConfirmationCipher(IConfiguration config)
        {
            var secret = config["Jwt:Key"]
                ?? throw new InvalidOperationException("Missing Jwt:Key configuration.");

            _key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        }

        public string Encrypt(Guid userId, string email, DateTimeOffset generatedAtUtc)
        {
            var emailBytes = Encoding.UTF8.GetBytes(email ?? string.Empty);
            var payload = new byte[16 + sizeof(long) + sizeof(short) + emailBytes.Length];

            userId.TryWriteBytes(payload.AsSpan(0, 16));
            BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(16, sizeof(long)), generatedAtUtc.ToUnixTimeSeconds());
            BinaryPrimitives.WriteInt16BigEndian(payload.AsSpan(24, sizeof(short)), checked((short)emailBytes.Length));
            emailBytes.CopyTo(payload.AsSpan(26));

            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipherText = new byte[payload.Length];
            var tag = new byte[16];

            using var aes = new AesGcm(_key, 16);
            aes.Encrypt(nonce, payload, cipherText, tag);

            var packed = new byte[nonce.Length + cipherText.Length + tag.Length];
            Buffer.BlockCopy(nonce, 0, packed, 0, nonce.Length);
            Buffer.BlockCopy(cipherText, 0, packed, nonce.Length, cipherText.Length);
            Buffer.BlockCopy(tag, 0, packed, nonce.Length + cipherText.Length, tag.Length);

            var token = WebEncoders.Base64UrlEncode(packed);
            if (token.Length > 250)
            {
                throw new InvalidOperationException("The generated confirmation URL token exceeds the supported length.");
            }

            return token;
        }

        public ConfirmationPayload Decrypt(string token)
        {
            var packed = WebEncoders.Base64UrlDecode(token);
            if (packed.Length < 36)
            {
                throw new InvalidOperationException("Invalid confirmation token.");
            }

            var nonce = packed.AsSpan(0, 12);
            var tag = packed.AsSpan(packed.Length - 16, 16);
            var cipherText = packed.AsSpan(12, packed.Length - 28);
            var payload = new byte[cipherText.Length];

            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(nonce, cipherText, tag, payload);

            var userId = new Guid(payload.AsSpan(0, 16));
            var unixTimeSeconds = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(16, sizeof(long)));
            var emailLength = BinaryPrimitives.ReadInt16BigEndian(payload.AsSpan(24, sizeof(short)));
            if (emailLength < 0 || payload.Length < 26 + emailLength)
            {
                throw new InvalidOperationException("Invalid confirmation token payload.");
            }

            var email = Encoding.UTF8.GetString(payload, 26, emailLength);
            var generatedAtUtc = DateTimeOffset.FromUnixTimeSeconds(unixTimeSeconds);

            return new ConfirmationPayload(userId, email, generatedAtUtc);
        }

        public sealed record ConfirmationPayload(Guid UserId, string Email, DateTimeOffset GeneratedAtUtc);
    }
}
