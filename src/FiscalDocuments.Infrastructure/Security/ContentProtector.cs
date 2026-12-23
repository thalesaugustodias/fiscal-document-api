using System.IO.Compression;
using System.Security.Cryptography;

namespace FiscalDocuments.Infrastructure.Security;

/// <summary>
/// Compacta e cifra o XML com AES-256-GCM. O id do documento entra como dado autenticado, então um conteúdo
/// copiado para outro registro não é decifrado. Formato: versão(1) | nonce(12) | tag(16) | conteúdo cifrado.
/// </summary>
public sealed class ContentProtector
{
    public const int KeySize = 32;

    private const byte FormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    private readonly byte[] _key;

    public ContentProtector(byte[] key)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException($"A chave deve ter {KeySize} bytes.", nameof(key));
        }

        _key = key;
    }

    public byte[] Protect(Guid documentId, ReadOnlySpan<byte> content)
    {
        var compressed = Compress(content);
        var output = new byte[HeaderSize + compressed.Length];
        output[0] = FormatVersion;
        var nonce = output.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, compressed, output.AsSpan(HeaderSize), output.AsSpan(1 + NonceSize, TagSize), documentId.ToByteArray());
        return output;
    }

    public byte[] Unprotect(Guid documentId, ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize || data[0] != FormatVersion)
        {
            throw new CryptographicException("Formato de conteúdo cifrado desconhecido.");
        }

        var compressed = new byte[data.Length - HeaderSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(data.Slice(1, NonceSize), data[HeaderSize..], data.Slice(1 + NonceSize, TagSize), compressed, documentId.ToByteArray());
        return Decompress(compressed);
    }

    private static byte[] Compress(ReadOnlySpan<byte> content)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Fastest))
        {
            brotli.Write(content);
        }

        return output.ToArray();
    }

    private static byte[] Decompress(byte[] compressed)
    {
        using var brotli = new BrotliStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var output = new MemoryStream();
        brotli.CopyTo(output);
        return output.ToArray();
    }
}
