using System;
using System.IO;
using System.Text;
using DSPQualitySystem.Save;

namespace DSPQualitySystem.OfflineTests
{
    /// <summary>
    /// v0.21.0: offline checks for the DSPCore sidecar frame codec
    /// ([int32 UTF-8 byte length][UTF-8 JSON]). The old .dsv trailer codec was removed together
    /// with the GameData.Export/Import save hooks; QualitySave.ExportSidecar/ImportSidecar now
    /// use this codec inside DSPCore's &lt;save&gt;.dspcore block.
    /// </summary>
    internal static partial class Program
    {
        private static void CheckSidecarCodecRoundTrip()
        {
            int[] lengths = { 1, 7, 64, 1000, 65536, 200 * 1024 };
            for (int i = 0; i < lengths.Length; i++)
            {
                string json = "{\"version\":1,\"gameName\":\"save-" + i + "\",\"pad\":\""
                    + new string((char)('a' + i), lengths[i]) + "\"}";
                byte[] expected = Encoding.UTF8.GetBytes(json);
                byte[] prefix = { 0x56, 0x46, 0x53, 0x41, 0x56, 0x45 }; // arbitrary leading bytes

                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(prefix);
                    QualitySidecarCodec.Write(writer, json);
                    writer.Flush();
                    byte[] frame = stream.ToArray();
                    Assert(frame.Length == prefix.Length + 4 + expected.Length,
                        "sidecar frame size must be prefix + int32 + UTF-8 payload, len=" + lengths[i]
                        + " got " + frame.Length);
                    Assert(frame[prefix.Length] == (expected.Length & 0xFF)
                        && frame[prefix.Length + 1] == ((expected.Length >> 8) & 0xFF)
                        && frame[prefix.Length + 2] == ((expected.Length >> 16) & 0xFF)
                        && frame[prefix.Length + 3] == ((expected.Length >> 24) & 0xFF),
                        "sidecar length prefix must be the UTF-8 byte count (little-endian int32)");

                    using (var reader = new BinaryReader(new MemoryStream(frame), Encoding.UTF8, false))
                    {
                        reader.BaseStream.Position = prefix.Length;
                        string read;
                        string reason;
                        Assert(QualitySidecarCodec.TryRead(reader, out read, out reason),
                            "sidecar frame must be readable: " + reason);
                        Assert(reason == "ok", "successful read reason must be ok, got " + reason);
                        Assert(string.Equals(json, read, StringComparison.Ordinal),
                            "sidecar payload must round trip exactly, len=" + lengths[i]);
                        Assert(reader.BaseStream.Position == frame.Length,
                            "sidecar read must stop exactly at the end of its frame");
                    }
                }
            }

            // Multi-byte UTF-8: the length field must count bytes, not UTF-16 chars.
            string unicode = "{\"name\":\"戴森球计划-品质系统-测试\",\"note\":\"éèê✓\"}";
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                QualitySidecarCodec.Write(writer, unicode);
                byte[] frame = stream.ToArray();
                int declared = BitConverter.ToInt32(frame, 0);
                Assert(declared == Encoding.UTF8.GetByteCount(unicode),
                    "length prefix must be UTF-8 byte count for multi-byte text");
                Assert(declared != unicode.Length, "test string must contain multi-byte characters");
                using (var reader = new BinaryReader(new MemoryStream(frame), Encoding.UTF8, false))
                {
                    string read;
                    string reason;
                    Assert(QualitySidecarCodec.TryRead(reader, out read, out reason),
                        "unicode sidecar frame must read: " + reason);
                    Assert(string.Equals(unicode, read, StringComparison.Ordinal),
                        "unicode payload must round trip");
                }
            }
        }

        private static void CheckSidecarCodecRejects()
        {
            byte[] validPayload = Encoding.UTF8.GetBytes("{\"version\":1,\"planets\":{}}");
            byte[] valid = SidecarFrame(validPayload);

            string reason;
            string read;
            Assert(!QualitySidecarCodec.TryRead(null, out read, out reason), "null reader must fail");
            Assert(read == null && reason == "reader is null", "null reader reason: " + reason);

            SidecarExpectReject(new byte[0], 0, "truncated length", "empty stream");
            SidecarExpectReject(new byte[] { 1, 2 }, 0, "truncated length", "2-byte length prefix");
            SidecarExpectReject(BitConverter.GetBytes(0), 0, "invalid payload length", "zero length");
            SidecarExpectReject(BitConverter.GetBytes(-5), 0, "invalid payload length", "negative length");
            SidecarExpectReject(BitConverter.GetBytes(QualitySidecarCodec.MaxPayloadBytes + 1), 0,
                "payload too large", "oversized declared length");

            byte[] truncated = new byte[4 + 5];
            Array.Copy(BitConverter.GetBytes(10), 0, truncated, 0, 4);
            Array.Copy(Encoding.ASCII.GetBytes("abcde"), 0, truncated, 4, 5);
            SidecarExpectReject(truncated, 0, "truncated payload", "declared length beyond stream");

            byte[] badUtf8 = new byte[4 + 2];
            Array.Copy(BitConverter.GetBytes(2), 0, badUtf8, 0, 4);
            badUtf8[4] = 0xFF;
            badUtf8[5] = 0xFE;
            SidecarExpectReject(badUtf8, 0, "invalid utf8", "invalid UTF-8 payload");

            // A rejected frame after a leading prefix restores the original stream position.
            byte[] withPrefix = new byte[3 + 4];
            Array.Copy(BitConverter.GetBytes(999), 0, withPrefix, 3, 4);
            SidecarExpectReject(withPrefix, 3, "truncated payload", "truncated after prefix");

            // A valid frame followed by bytes is consumed once; a second read cannot reuse it.
            using (var stream = new MemoryStream(SidecarConcat(valid, new byte[] { 9, 9, 9, 9 })))
            using (var reader = new BinaryReader(stream, Encoding.UTF8, false))
            {
                Assert(QualitySidecarCodec.TryRead(reader, out read, out reason),
                    "valid frame before trailing bytes must read: " + reason);
                Assert(stream.Position == valid.Length, "first read must stop at end of its own frame");
                Assert(!QualitySidecarCodec.TryRead(reader, out read, out reason),
                    "trailing junk must not be accepted as a second payload");
                Assert(reason == "invalid payload length" || reason == "truncated length"
                    || reason == "payload too large" || reason == "truncated payload",
                    "unexpected trailing-junk reason: " + reason);
            }
        }

        private static void CheckSidecarCodecArguments()
        {
            bool threw = false;
            try
            {
                QualitySidecarCodec.Write(null, "{}");
            }
            catch (ArgumentNullException)
            {
                threw = true;
            }
            Assert(threw, "null writer must throw ArgumentNullException");

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                string[] invalid = { null, "", "   ", "\t\r\n" };
                for (int i = 0; i < invalid.Length; i++)
                {
                    threw = false;
                    try
                    {
                        QualitySidecarCodec.Write(writer, invalid[i]);
                    }
                    catch (ArgumentException)
                    {
                        threw = true;
                    }
                    Assert(threw, "invalid payload #" + i + " must throw ArgumentException");
                    Assert(stream.Length == 0, "a rejected payload must not write any bytes");
                }
            }
        }

        // ------------------------------------------------------------------ helpers

        private static byte[] SidecarFrame(byte[] payload)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(payload.Length);
                writer.Write(payload);
                return stream.ToArray();
            }
        }

        private static byte[] SidecarConcat(byte[] left, byte[] right)
        {
            byte[] result = new byte[left.Length + right.Length];
            Array.Copy(left, 0, result, 0, left.Length);
            Array.Copy(right, 0, result, left.Length, right.Length);
            return result;
        }

        private static void SidecarExpectReject(byte[] bytes, int startPosition, string expectedReason, string what)
        {
            using (var stream = new MemoryStream(bytes))
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                stream.Position = startPosition;
                string read;
                string reason;
                Assert(!QualitySidecarCodec.TryRead(reader, out read, out reason),
                    what + ": must be rejected");
                Assert(read == null, what + ": payload must stay null");
                Assert(reason == expectedReason,
                    what + ": expected reason '" + expectedReason + "', got '" + reason + "'");
                Assert(stream.Position == startPosition,
                    what + ": rejected read must restore the stream position (got " + stream.Position + ")");
            }
        }
    }
}
