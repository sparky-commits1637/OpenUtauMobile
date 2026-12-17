using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenUtau.Core;

namespace OpenUtauMobile.Storage
{
    /// <summary>创建备份时可选的保护设置，密码为空表示不加密。</summary>
    public sealed record BackupOptions(string? Password, string? Hint, string? Question, string? Answer);

    /// <summary>从 .oubf 明文头部读到的信息，不需要密码即可显示。</summary>
    public sealed record BackupInfo(bool Encrypted, string? Hint, string? Question, string? CreatedBy, string? Created);

    /// <summary>密码或恢复答案不正确，或加密内容已损坏。</summary>
    public sealed class BackupAuthException : Exception
    {
        public BackupAuthException(string message) : base(message) { }
    }

    /// <summary>
    /// .oubf 备份：明文头部 + zip（可选 AES-GCM 分块加密）。
    /// 密码与恢复答案各派生一把密钥，用来包裹同一把随机数据密钥。
    /// </summary>
    public static class BackupService
    {
        private static readonly byte[] Magic = "OUBF"u8.ToArray();
        private const byte FormatVersion = 1;
        private const int ChunkSize = 1 << 20;
        private const int Iterations = 200_000;
        private const string ManifestName = "manifest.json";
        private const string DataPrefix = "data/";
        /// <summary>偏好设置文件名，位于工作区根目录。</summary>
        public const string SettingsFileName = "prefs.json";
        private const string TemporaryPrefix = ".opum-transfer-";

        /// <summary>把工作区打包为 .oubf，可选加密。日志和备份文件本身不会被收入。</summary>
        public static async Task CreateAsync(string sourceRoot, string outputPath, BackupOptions options,
            IProgress<string>? progress, CancellationToken cancellationToken)
        {
            string temp = outputPath + ".zip.tmp";
            try
            {
                await Task.Run(() => WriteZip(sourceRoot, temp, progress, cancellationToken), cancellationToken);
                await using FileStream output = new(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
                bool encrypted = !string.IsNullOrEmpty(options.Password);
                byte[]? dataKey = encrypted ? RandomNumberGenerator.GetBytes(32) : null;
                byte[] header = BuildHeader(options, dataKey);
                await output.WriteAsync(Magic, cancellationToken);
                output.WriteByte(FormatVersion);
                await output.WriteAsync(BitConverter.GetBytes(header.Length), cancellationToken);
                await output.WriteAsync(header, cancellationToken);
                await using FileStream zip = new(temp, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (dataKey == null) await zip.CopyToAsync(output, cancellationToken);
                else await EncryptStreamAsync(zip, output, dataKey, cancellationToken);
            }
            catch
            {
                TryDelete(outputPath);
                throw;
            }
            finally { TryDelete(temp); }
        }

        /// <summary>读取头部信息，文件不是 .oubf 时抛出 <see cref="InvalidDataException"/>。</summary>
        public static BackupInfo ReadInfo(string path)
        {
            using FileStream stream = File.OpenRead(path);
            using JsonDocument document = ReadHeader(stream, out _);
            JsonElement root = document.RootElement;
            return new BackupInfo(root.GetProperty("encrypted").GetBoolean(),
                GetString(root, "hint"), GetString(root, "question"), GetString(root, "app"), GetString(root, "created"));
        }

        /// <summary>
        /// 还原到工作区，从不覆盖已有文件：目标已存在时放进“Restored backup 时间戳”文件夹。
        /// <paramref name="secret"/> 是密码或恢复答案，<paramref name="isAnswer"/> 指明是哪一种。返回写出的文件数。
        /// </summary>
        public static async Task<int> RestoreAsync(string backupPath, string destinationRoot, string? secret, bool isAnswer,
            bool restoreSettings, IProgress<string>? progress, CancellationToken cancellationToken)
        {
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(backupPath))!, TemporaryPrefix + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                await using (FileStream input = File.OpenRead(backupPath))
                {
                    using JsonDocument document = ReadHeader(input, out long payloadStart);
                    JsonElement root = document.RootElement;
                    input.Position = payloadStart;
                    await using FileStream zipOut = new(temp, FileMode.Create, FileAccess.Write, FileShare.None);
                    if (!root.GetProperty("encrypted").GetBoolean()) await input.CopyToAsync(zipOut, cancellationToken);
                    else
                    {
                        byte[] dataKey = UnwrapKey(root, secret, isAnswer);
                        await DecryptStreamAsync(input, zipOut, dataKey, cancellationToken);
                    }
                }
                return await Task.Run(() => ExtractZip(temp, destinationRoot, restoreSettings, progress, cancellationToken), cancellationToken);
            }
            finally { TryDelete(temp); }
        }

        private static void WriteZip(string sourceRoot, string zipPath, IProgress<string>? progress, CancellationToken token)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceRoot));
            string logs = Path.TrimEndingDirectorySeparator(Path.GetFullPath(PathManager.Inst.LogsPath));
            List<(string Path, long Size, string Hash)> manifest = [];
            using FileStream file = new(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            using ZipArchive archive = new(file, ZipArchiveMode.Create, leaveOpen: false);
            foreach (string path in EnumerateFiles(root, logs))
            {
                token.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                progress?.Report(relative);
                try
                {
                    using FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    ZipArchiveEntry entry = archive.CreateEntry(DataPrefix + relative, CompressionLevel.Fastest);
                    using Stream target = entry.Open();
                    using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        target.Write(buffer, 0, read);
                        hash.AppendData(buffer, 0, read);
                        total += read;
                    }
                    manifest.Add((relative, total, Convert.ToHexString(hash.GetHashAndReset())));
                }
                catch (IOException) { /* 正在被写入或被占用的文件跳过，其余内容照常备份。 */ }
                catch (UnauthorizedAccessException) { }
            }
            ZipArchiveEntry manifestEntry = archive.CreateEntry(ManifestName);
            using Utf8JsonWriter writer = new(manifestEntry.Open());
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteStartArray("files");
            foreach ((string path, long size, string hash) in manifest)
            {
                writer.WriteStartObject();
                writer.WriteString("path", path);
                writer.WriteNumber("size", size);
                writer.WriteString("sha256", hash);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        private static IEnumerable<string> EnumerateFiles(string root, string logs)
        {
            Stack<string> pending = new([root]);
            while (pending.Count > 0)
            {
                string directory = pending.Pop();
                foreach (FileSystemInfo item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                {
                    if (item.LinkTarget != null || item.Name.StartsWith(TemporaryPrefix, StringComparison.Ordinal)) continue;
                    if (item is DirectoryInfo)
                    {
                        if (!string.Equals(item.FullName, logs, StringComparison.Ordinal)) pending.Push(item.FullName);
                    }
                    else if (!item.Name.EndsWith(".oubf", StringComparison.OrdinalIgnoreCase) &&
                             !item.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) yield return item.FullName;
                }
            }
        }

        private static int ExtractZip(string zipPath, string destinationRoot, bool restoreSettings, IProgress<string>? progress, CancellationToken token)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationRoot));
            string fallback = "Restored backup " + DateTime.Now.ToString("yyyyMMdd-HHmm");
            using ZipArchive archive = ZipFile.OpenRead(zipPath);
            ZipArchiveEntry manifestEntry = archive.GetEntry(ManifestName) ?? throw new InvalidDataException("Backup manifest is missing.");
            Dictionary<string, string> hashes = new(StringComparer.Ordinal);
            using (Stream manifestStream = manifestEntry.Open())
            using (JsonDocument manifest = JsonDocument.Parse(manifestStream))
                foreach (JsonElement file in manifest.RootElement.GetProperty("files").EnumerateArray())
                    hashes[file.GetProperty("path").GetString()!] = file.GetProperty("sha256").GetString()!;
            int count = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (!entry.FullName.StartsWith(DataPrefix, StringComparison.Ordinal) || entry.FullName.EndsWith('/')) continue;
                string relative = entry.FullName[DataPrefix.Length..];
                if (!hashes.TryGetValue(relative, out string? expected)) throw new InvalidDataException("Backup contains an unlisted file: " + relative);
                string destination = Path.GetFullPath(Path.Combine(root, relative));
                if (!destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new InvalidDataException("Backup contains an unsafe path: " + relative);
                if (restoreSettings && string.Equals(relative, SettingsFileName, StringComparison.Ordinal) && File.Exists(destination))
                {
                    // 用户选择还原设置：先保留当前设置的副本，再用备份中的设置替换。
                    File.Copy(destination, destination + ".before-restore", overwrite: true);
                    File.Delete(destination);
                }
                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    destination = Path.GetFullPath(Path.Combine(root, fallback, relative));
                    if (!destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                }
                progress?.Report(relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                string partial = destination + ".partial";
                using (Stream source = entry.Open())
                using (FileStream target = new(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        target.Write(buffer, 0, read);
                        hash.AppendData(buffer, 0, read);
                    }
                    if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase))
                    {
                        target.Close();
                        TryDelete(partial);
                        throw new InvalidDataException("Checksum mismatch: " + relative);
                    }
                }
                File.Move(partial, destination);
                count++;
            }
            return count;
        }

        private static byte[] BuildHeader(BackupOptions options, byte[]? dataKey)
        {
            using MemoryStream stream = new();
            using (Utf8JsonWriter writer = new(stream))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("encrypted", dataKey != null);
                writer.WriteString("app", "OpenUtauMobile");
                writer.WriteString("created", DateTime.UtcNow.ToString("o"));
                if (!string.IsNullOrWhiteSpace(options.Hint)) writer.WriteString("hint", options.Hint.Trim());
                if (dataKey != null)
                {
                    writer.WriteNumber("iterations", Iterations);
                    WriteWrap(writer, "pw", options.Password!, dataKey);
                    if (!string.IsNullOrWhiteSpace(options.Question) && !string.IsNullOrWhiteSpace(options.Answer))
                    {
                        writer.WriteString("question", options.Question.Trim());
                        WriteWrap(writer, "rec", NormalizeAnswer(options.Answer), dataKey);
                    }
                }
                writer.WriteEndObject();
            }
            return stream.ToArray();
        }

        /// <summary>答案统一规范化，避免大小写和首尾空格造成“答对了却打不开”。</summary>
        private static string NormalizeAnswer(string answer) => answer.Trim().ToLowerInvariant();

        private static byte[] DeriveKey(string secret, byte[] salt, int iterations) =>
            Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, iterations, HashAlgorithmName.SHA256, 32);

        private static void WriteWrap(Utf8JsonWriter writer, string prefix, string secret, byte[] dataKey)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(16);
            byte[] nonce = RandomNumberGenerator.GetBytes(12);
            byte[] wrapped = new byte[dataKey.Length];
            byte[] tag = new byte[16];
            using (AesGcm aes = new(DeriveKey(secret, salt, Iterations), 16)) aes.Encrypt(nonce, dataKey, wrapped, tag);
            writer.WriteString(prefix + "Salt", Convert.ToBase64String(salt));
            writer.WriteString(prefix + "Nonce", Convert.ToBase64String(nonce));
            writer.WriteString(prefix + "Tag", Convert.ToBase64String(tag));
            writer.WriteString(prefix + "Key", Convert.ToBase64String(wrapped));
        }

        private static byte[] UnwrapKey(JsonElement root, string? secret, bool isAnswer)
        {
            string prefix = isAnswer ? "rec" : "pw";
            if (string.IsNullOrEmpty(secret) || !root.TryGetProperty(prefix + "Key", out _))
                throw new BackupAuthException("Wrong password or damaged file.");
            int iterations = root.GetProperty("iterations").GetInt32();
            byte[] salt = Convert.FromBase64String(root.GetProperty(prefix + "Salt").GetString()!);
            byte[] nonce = Convert.FromBase64String(root.GetProperty(prefix + "Nonce").GetString()!);
            byte[] tag = Convert.FromBase64String(root.GetProperty(prefix + "Tag").GetString()!);
            byte[] wrapped = Convert.FromBase64String(root.GetProperty(prefix + "Key").GetString()!);
            byte[] key = new byte[wrapped.Length];
            try
            {
                using AesGcm aes = new(DeriveKey(isAnswer ? NormalizeAnswer(secret) : secret, salt, iterations), 16);
                aes.Decrypt(nonce, wrapped, tag, key);
            }
            catch (CryptographicException)
            {
                throw new BackupAuthException("Wrong password or damaged file.");
            }
            return key;
        }

        private static async Task EncryptStreamAsync(Stream input, Stream output, byte[] key, CancellationToken token)
        {
            using AesGcm aes = new(key, 16);
            byte[] current = new byte[ChunkSize];
            byte[] next = new byte[ChunkSize];
            int currentLength = await ReadBlockAsync(input, current, token);
            long index = 0;
            while (true)
            {
                int nextLength = currentLength == ChunkSize ? await ReadBlockAsync(input, next, token) : 0;
                bool final = nextLength == 0;
                byte[] nonce = RandomNumberGenerator.GetBytes(12);
                byte[] cipher = new byte[currentLength];
                byte[] tag = new byte[16];
                aes.Encrypt(nonce, current.AsSpan(0, currentLength), cipher, tag, ChunkAad(index, final));
                output.WriteByte(final ? (byte)1 : (byte)0);
                await output.WriteAsync(BitConverter.GetBytes(currentLength), token);
                await output.WriteAsync(nonce, token);
                await output.WriteAsync(tag, token);
                await output.WriteAsync(cipher, token);
                if (final) return;
                (current, next) = (next, current);
                currentLength = nextLength;
                index++;
            }
        }

        private static async Task DecryptStreamAsync(Stream input, Stream output, byte[] key, CancellationToken token)
        {
            using AesGcm aes = new(key, 16);
            long index = 0;
            byte[] lengthBytes = new byte[4];
            while (true)
            {
                int flag = input.ReadByte();
                if (flag < 0) throw new InvalidDataException("Backup is truncated.");
                await input.ReadExactlyAsync(lengthBytes, token);
                int length = BitConverter.ToInt32(lengthBytes);
                if (length < 0 || length > ChunkSize) throw new InvalidDataException("Backup is damaged.");
                byte[] nonce = new byte[12];
                byte[] tag = new byte[16];
                byte[] cipher = new byte[length];
                await input.ReadExactlyAsync(nonce, token);
                await input.ReadExactlyAsync(tag, token);
                await input.ReadExactlyAsync(cipher, token);
                byte[] plain = new byte[length];
                try { aes.Decrypt(nonce, cipher, tag, plain, ChunkAad(index, flag == 1)); }
                catch (CryptographicException) { throw new BackupAuthException("Wrong password or damaged file."); }
                await output.WriteAsync(plain, token);
                if (flag == 1) return;
                index++;
            }
        }

        private static byte[] ChunkAad(long index, bool final)
        {
            byte[] aad = new byte[9];
            BitConverter.TryWriteBytes(aad, index);
            aad[8] = final ? (byte)1 : (byte)0;
            return aad;
        }

        private static async Task<int> ReadBlockAsync(Stream input, byte[] buffer, CancellationToken token)
        {
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await input.ReadAsync(buffer.AsMemory(total), token);
                if (read == 0) break;
                total += read;
            }
            return total;
        }

        private static JsonDocument ReadHeader(Stream stream, out long payloadStart)
        {
            byte[] magic = new byte[Magic.Length];
            if (stream.Read(magic, 0, magic.Length) != magic.Length || !magic.AsSpan().SequenceEqual(Magic))
                throw new InvalidDataException("Not an OpenUtau backup file.");
            int version = stream.ReadByte();
            if (version != FormatVersion) throw new InvalidDataException("Unsupported backup version: " + version);
            byte[] lengthBytes = new byte[4];
            stream.ReadExactly(lengthBytes);
            int length = BitConverter.ToInt32(lengthBytes);
            if (length <= 0 || length > 1 << 20) throw new InvalidDataException("Backup header is damaged.");
            byte[] header = new byte[length];
            stream.ReadExactly(header);
            payloadStart = stream.Position;
            return JsonDocument.Parse(header);
        }

        private static string? GetString(JsonElement root, string name) =>
            root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
