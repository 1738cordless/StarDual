using System;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace ValleyDuo.Services;

/// <summary>
/// AES-256-GCM with a key that Android Keystore creates and never hands to the app.
/// Output layout: format version (1 byte), IV length (1 byte), IV, ciphertext + tag.
/// </summary>
internal static class KeystoreCipher
{
    private const string Provider = "AndroidKeyStore";
    private const string KeyAlias = "valleyduo_steam_session";
    private const string Transformation = "AES/GCM/NoPadding";
    private const byte FormatVersion = 1;
    private const int TagBits = 128;

    public static byte[] Encrypt(byte[] plain)
    {
        try
        {
            return EncryptWith(FindKey() ?? CreateKey(), plain);
        }
        catch (GeneralSecurityException)
        {
            // Android can invalidate a key (for example after a system restore). Start over with a new one.
            return EncryptWith(CreateKey(), plain);
        }
    }

    public static byte[] Decrypt(byte[] blob)
    {
        if (blob.Length < 2 || blob[0] != FormatVersion || blob.Length <= 2 + blob[1])
            throw new FormatException("Unrecognised encrypted data.");

        var key = FindKey() ?? throw new InvalidOperationException("The encryption key is missing.");
        int ivLength = blob[1];
        using var cipher = Cipher.GetInstance(Transformation)!;
        using var spec = new GCMParameterSpec(TagBits, blob, 2, ivLength);
        cipher.Init(CipherMode.DecryptMode, key, spec);
        int start = 2 + ivLength;
        return cipher.DoFinal(blob, start, blob.Length - start)!;
    }

    private static byte[] EncryptWith(IKey key, byte[] plain)
    {
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, key);
        byte[] iv = cipher.GetIV()!;
        byte[] body = cipher.DoFinal(plain)!;

        var blob = new byte[2 + iv.Length + body.Length];
        blob[0] = FormatVersion;
        blob[1] = (byte)iv.Length;
        iv.CopyTo(blob, 2);
        body.CopyTo(blob, 2 + iv.Length);
        return blob;
    }

    private static IKey? FindKey()
    {
        using var store = KeyStore.GetInstance(Provider)!;
        store.Load(null);
        return store.GetKey(KeyAlias, null);
    }

    /// <summary>Creates the key, replacing any existing one with the same alias.</summary>
    private static IKey CreateKey()
    {
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        using var builder = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        builder.SetKeySize(256);
        builder.SetBlockModes(KeyProperties.BlockModeGcm);
        builder.SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone);
        generator.Init(builder.Build());
        return generator.GenerateKey()!;
    }
}
