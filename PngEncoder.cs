using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace TinyUtility
{
  /// <summary>
  /// Minimal PNG writer (8-bit RGBA, no filtering). Texture2D.EncodeToPNG is stripped from this
  /// game's Unity build, so the UI dump writes PNGs itself.
  /// </summary>
  public static class PngEncoder
  {
    /// <param name="pixels">Unity order: bottom row first.</param>
    public static byte[] Encode(Color32[] pixels, int width, int height)
    {
      // Raw image data: each row (top first) starts with filter byte 0.
      var raw = new byte[height * (width * 4 + 1)];
      int o = 0;
      for (int y = height - 1; y >= 0; y--)
      {
        raw[o++] = 0;
        for (int x = 0; x < width; x++)
        {
          Color32 c = pixels[y * width + x];
          raw[o++] = c.r; raw[o++] = c.g; raw[o++] = c.b; raw[o++] = c.a;
        }
      }

      using (var png = new MemoryStream())
      {
        png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

        var ihdr = new byte[13];
        WriteBE(ihdr, 0, (uint)width);
        WriteBE(ihdr, 4, (uint)height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        WriteChunk(png, "IHDR", ihdr);

        WriteChunk(png, "IDAT", Zlib(raw));
        WriteChunk(png, "IEND", new byte[0]);
        return png.ToArray();
      }
    }

    private static byte[] Zlib(byte[] data)
    {
      using (var ms = new MemoryStream())
      {
        ms.WriteByte(0x78); ms.WriteByte(0x9C); // zlib header, default compression
        using (var deflate = new DeflateStream(ms, CompressionMode.Compress, true))
          deflate.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (byte d in data) { a = (a + d) % 65521; b = (b + a) % 65521; }
        var adler = new byte[4];
        WriteBE(adler, 0, (b << 16) | a);
        ms.Write(adler, 0, 4);
        return ms.ToArray();
      }
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
      var len = new byte[4];
      WriteBE(len, 0, (uint)data.Length);
      s.Write(len, 0, 4);
      byte[] typeBytes = Encoding.ASCII.GetBytes(type);
      s.Write(typeBytes, 0, 4);
      s.Write(data, 0, data.Length);
      uint crc = Crc(typeBytes, 0xFFFFFFFFu);
      crc = Crc(data, crc) ^ 0xFFFFFFFFu;
      var crcBytes = new byte[4];
      WriteBE(crcBytes, 0, crc);
      s.Write(crcBytes, 0, 4);
    }

    private static uint[] _crcTable;

    private static uint Crc(byte[] data, uint crc)
    {
      if (_crcTable == null)
      {
        _crcTable = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
          uint c = n;
          for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
          _crcTable[n] = c;
        }
      }
      foreach (byte d in data) crc = _crcTable[(crc ^ d) & 0xFF] ^ (crc >> 8);
      return crc;
    }

    private static void WriteBE(byte[] b, int i, uint v)
    {
      b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v;
    }
  }
}
