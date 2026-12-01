using Android.Security.Keystore;
using DianGeJi.Core;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace DianGeJi.Droid;

/// <summary>
/// 用 Android Keystore 里的 AES-256-GCM 密钥加密。密钥存在系统安全区，不能导出：
/// 别人拷走数据文件也解不开；卸载重装后需要重新填写 Secret、重新登录。
/// 密文格式：12 字节 IV + 密文（含 16 字节 GCM 校验）。
/// </summary>
public sealed class KeystoreProtector : ISecretProtector
{
    private const string Alias = "diangeji-secret";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int IvLength = 12;

    private readonly object _gate = new();
    private IKey? _key;

    private IKey Key()
    {
        if (_key != null)
            return _key;
        var ks = KeyStore.GetInstance("AndroidKeyStore")!;
        ks.Load(null);
        _key = ks.GetKey(Alias, null);
        if (_key == null)
        {
            var gen = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
            gen.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
                .SetKeySize(256)
                .Build());
            _key = gen.GenerateKey()!;
        }
        return _key;
    }

    public byte[] Protect(byte[] plain)
    {
        lock (_gate)
        {
            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.EncryptMode, Key());
            var iv = cipher.GetIV()!;
            var data = cipher.DoFinal(plain)!;
            var result = new byte[iv.Length + data.Length];
            Buffer.BlockCopy(iv, 0, result, 0, iv.Length);
            Buffer.BlockCopy(data, 0, result, iv.Length, data.Length);
            return result;
        }
    }

    public byte[] Unprotect(byte[] blob)
    {
        if (blob.Length <= IvLength)
            throw new ArgumentException("密文太短");
        lock (_gate)
        {
            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, blob[..IvLength]));
            return cipher.DoFinal(blob[IvLength..])!;
        }
    }
}
