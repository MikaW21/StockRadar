using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace StockRadar
{
    // 密钥独立于 Preferences，普通设置的保存、导出和导入均不接触此文件。
    internal sealed class AiCredentials
    {
        static readonly byte[] Purpose = Encoding.UTF8.GetBytes("StockRadar.OpenAI.ApiKey.v1");
        readonly string file;

        internal AiCredentials(string preferencesFile)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(preferencesFile));
            file = Path.Combine(folder, "openai.dpapi");
        }

        internal bool Exists { get { return File.Exists(file); } }

        internal string Load()
        {
            byte[] plain = null;
            try
            {
                byte[] encrypted;
                using (var stream = File.OpenRead(file))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length == 0 || stream.Length > 16384) throw new InvalidDataException();
                    encrypted = reader.ReadBytes((int)stream.Length);
                }
                plain = ProtectedData.Unprotect(encrypted, Purpose, DataProtectionScope.CurrentUser);
                string key = Encoding.UTF8.GetString(plain);
                if (!AiClient.ValidKey(key)) throw new InvalidDataException();
                return key;
            }
            catch (FileNotFoundException) { return ""; }
            catch (DirectoryNotFoundException) { return ""; }
            catch (Exception) { throw new AiException("无法读取保存的密钥，请使用原 Windows 账户或重新填写密钥。"); }
            finally { if (plain != null) Array.Clear(plain, 0, plain.Length); }
        }

        internal void Save(string key)
        {
            if (!AiClient.ValidKey(key)) throw new AiException("请填写完整的 OpenAI API 密钥。");
            byte[] plain = Encoding.UTF8.GetBytes(key);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool pending = false;
            try
            {
                byte[] encrypted = ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                // 密文写入同目录新文件。失败时保留原文件，不回退到明文或先删后写。
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    pending = true;
                    stream.Write(encrypted, 0, encrypted.Length);
                    stream.Flush(true);
                }
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
                pending = false;
            }
            catch (Exception) { throw new AiException("无法在本机加密保存密钥，请检查 Windows 账户及目录写入权限。"); }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
                if (pending)
                {
                    try { File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        internal void Delete()
        {
            try { File.Delete(file); }
            catch (DirectoryNotFoundException) { }
            catch (Exception) { throw new AiException("无法删除已保存的密钥，请检查目录写入权限后重试。"); }
        }
    }
}
