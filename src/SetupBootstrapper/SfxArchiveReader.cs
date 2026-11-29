using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SetupBootstrapper
{
    /// <summary>
    /// Reads and extracts a ZIP payload appended to a self-extracting executable:
    /// [Stub EXE bytes][ZIP archive bytes][8-byte Int64 zipOffset][8-byte ASCII "ATRSFX01"]
    /// </summary>
    public static class SfxArchiveReader
    {
        public const string MagicSignature = "ATRSFX01";
        public const int TrailerLength = 16; // 8-byte Int64 offset + 8-byte ASCII magic

        public static bool TryReadPayloadBounds(string exePath, out long zipOffset, out long zipLength)
        {
            zipOffset = 0;
            zipLength = 0;

            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return false;

            using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < TrailerLength)
                    return false;

                fs.Seek(-TrailerLength, SeekOrigin.End);
                byte[] trailer = new byte[TrailerLength];
                int read = fs.Read(trailer, 0, TrailerLength);
                if (read != TrailerLength)
                    return false;

                string magic = Encoding.ASCII.GetString(trailer, 8, 8);
                if (!string.Equals(magic, MagicSignature, StringComparison.Ordinal))
                    return false;

                long offset = BitConverter.ToInt64(trailer, 0);
                long payloadEnd = fs.Length - TrailerLength;
                if (offset <= 0 || offset >= payloadEnd)
                    return false;

                zipOffset = offset;
                zipLength = payloadEnd - offset;
                return true;
            }
        }

        public static void ExtractPayload(
            string exePath,
            string destinationDir,
            Action<int, int, string> onProgress = null)
        {
            if (!TryReadPayloadBounds(exePath, out long zipOffset, out long zipLength))
            {
                throw new InvalidDataException(
                    "This executable does not contain an embedded SetupWizard package (missing ATRSFX01 payload trailer).");
            }

            Directory.CreateDirectory(destinationDir);
            string normalizedDest = Path.GetFullPath(destinationDir);
            if (!normalizedDest.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                normalizedDest += Path.DirectorySeparatorChar;
            }

            using (var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sub = new SubStream(fs, zipOffset, zipLength))
            using (var archive = new ZipArchive(sub, ZipArchiveMode.Read, leaveOpen: false))
            {
                int total = archive.Entries.Count;
                int current = 0;

                foreach (var entry in archive.Entries)
                {
                    current++;
                    onProgress?.Invoke(current, total, entry.FullName);

                    string targetPath = Path.GetFullPath(Path.Combine(destinationDir, entry.FullName));
                    if (!targetPath.StartsWith(normalizedDest, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new IOException($"Blocked unsafe archive entry path: {entry.FullName}");
                    }

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(targetPath);
                    }
                    else
                    {
                        string parent = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }
                        entry.ExtractToFile(targetPath, overwrite: true);
                    }
                }
            }
        }

        /// <summary>
        /// Helper to pack a stub EXE + ZIP file into a single self-extracting EXE.
        /// </summary>
        public static void Pack(string stubExePath, string zipPath, string outputExePath)
        {
            string outDir = Path.GetDirectoryName(outputExePath);
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            using (var output = new FileStream(outputExePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (var stub = new FileStream(stubExePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    stub.CopyTo(output);
                }

                long zipOffset = output.Position;

                using (var zip = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    zip.CopyTo(output);
                }

                byte[] offsetBytes = BitConverter.GetBytes(zipOffset);
                byte[] magicBytes = Encoding.ASCII.GetBytes(MagicSignature);
                output.Write(offsetBytes, 0, offsetBytes.Length);
                output.Write(magicBytes, 0, magicBytes.Length);
            }
        }

        private sealed class SubStream : Stream
        {
            private readonly Stream _inner;
            private readonly long _offset;
            private readonly long _length;
            private long _position;

            public SubStream(Stream inner, long offset, long length)
            {
                _inner = inner;
                _offset = offset;
                _length = length;
                _position = 0;
                _inner.Seek(_offset, SeekOrigin.Begin);
            }

            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => _length;

            public override long Position
            {
                get => _position;
                set => Seek(value, SeekOrigin.Begin);
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                long remaining = _length - _position;
                if (remaining <= 0)
                    return 0;

                int toRead = (int)Math.Min(count, remaining);
                _inner.Seek(_offset + _position, SeekOrigin.Begin);
                int read = _inner.Read(buffer, offset, toRead);
                _position += read;
                return read;
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                long target;
                switch (origin)
                {
                    case SeekOrigin.Begin:
                        target = offset;
                        break;
                    case SeekOrigin.Current:
                        target = _position + offset;
                        break;
                    case SeekOrigin.End:
                        target = _length + offset;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(origin));
                }

                if (target < 0 || target > _length)
                    throw new ArgumentOutOfRangeException(nameof(offset));

                _position = target;
                _inner.Seek(_offset + _position, SeekOrigin.Begin);
                return _position;
            }

            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
