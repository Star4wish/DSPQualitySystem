using System;
using System.IO;
using System.Text;

namespace DSPQualitySystem.Save
{
    /// <summary>
    /// v0.21.0: framing for the quality document stored inside this mod's DSPCore sidecar block.
    /// DSPCore delimits each mod's block; inside it we write [int32 payloadLength][UTF-8 JSON].
    /// The codec is pure (no BepInEx/Unity/game references) so the offline test project links
    /// and exercises the exact framing used by QualitySave.ExportSidecar/ImportSidecar.
    /// </summary>
    public static class QualitySidecarCodec
    {
        /// <summary>Defensive bound matching the DSPCore sidecar per-block ceiling (64 MB).</summary>
        public const int MaxPayloadBytes = 64 * 1024 * 1024;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        /// <summary>
        /// Write one length-prefixed UTF-8 JSON payload. Null, empty, whitespace-only or
        /// oversized documents are rejected before anything is written to the writer.
        /// </summary>
        public static void Write(BinaryWriter writer, string json)
        {
            if (writer == null)
            {
                throw new ArgumentNullException("writer");
            }
            if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
            {
                throw new ArgumentException("payload must not be null or empty", "json");
            }

            byte[] payload = StrictUtf8.GetBytes(json);
            if (payload.Length > MaxPayloadBytes)
            {
                throw new ArgumentException("payload exceeds " + MaxPayloadBytes + " bytes", "json");
            }

            writer.Write(payload.Length);
            writer.Write(payload);
        }

        /// <summary>
        /// Read one frame. On failure the reader's stream position is restored (when seekable),
        /// json is null and reason describes the rejection. On success the stream is left just
        /// after the frame and reason is "ok".
        /// </summary>
        public static bool TryRead(BinaryReader reader, out string json, out string reason)
        {
            json = null;
            if (reader == null)
            {
                reason = "reader is null";
                return false;
            }

            Stream stream = reader.BaseStream;
            if (stream == null || !stream.CanRead)
            {
                reason = "stream cannot read";
                return false;
            }

            bool seekable = stream.CanSeek;
            long start = -1;
            if (seekable)
            {
                try
                {
                    start = stream.Position;
                }
                catch (Exception)
                {
                    seekable = false;
                }
            }

            int length;
            try
            {
                length = reader.ReadInt32();
            }
            catch (Exception)
            {
                Restore(stream, start, seekable);
                reason = "truncated length";
                return false;
            }

            if (length <= 0)
            {
                Restore(stream, start, seekable);
                reason = "invalid payload length";
                return false;
            }
            if (length > MaxPayloadBytes)
            {
                Restore(stream, start, seekable);
                reason = "payload too large";
                return false;
            }

            if (seekable)
            {
                long remaining;
                try
                {
                    remaining = stream.Length - stream.Position;
                }
                catch (Exception)
                {
                    remaining = -1;
                }
                if (remaining >= 0 && remaining < length)
                {
                    Restore(stream, start, seekable);
                    reason = "truncated payload";
                    return false;
                }
            }

            byte[] payload;
            try
            {
                payload = reader.ReadBytes(length);
            }
            catch (Exception)
            {
                Restore(stream, start, seekable);
                reason = "truncated payload";
                return false;
            }

            if (payload == null || payload.Length != length)
            {
                Restore(stream, start, seekable);
                reason = "truncated payload";
                return false;
            }

            try
            {
                json = StrictUtf8.GetString(payload);
            }
            catch (Exception)
            {
                json = null;
                Restore(stream, start, seekable);
                reason = "invalid utf8";
                return false;
            }

            reason = "ok";
            return true;
        }

        private static void Restore(Stream stream, long start, bool seekable)
        {
            if (!seekable || start < 0)
            {
                return;
            }
            try
            {
                stream.Position = start;
            }
            catch (Exception)
            {
                // Position restoration is best-effort for already rejected frames.
            }
        }
    }
}
