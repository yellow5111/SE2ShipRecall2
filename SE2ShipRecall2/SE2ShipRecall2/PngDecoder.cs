using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SE2ShipRecall2;

internal static class PngDecoder
{
	public static byte[]? DecodeRgba(byte[] png, out int width, out int height)
	{
		width = (height = 0);
		if (png.Length < 33 || png[1] != 80 || png[2] != 78 || png[3] != 71)
		{
			return null;
		}
		int num = 8;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		using MemoryStream memoryStream = new MemoryStream();
		int num6;
		int num5;
		for (; num + 8 <= png.Length; num = num6 + num5 + 4)
		{
			num5 = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(num));
			string text = Encoding.ASCII.GetString(png, num + 4, 4);
			num6 = num + 8;
			switch (text)
			{
			case "IHDR":
				width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(num6));
				height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(num6 + 4));
				num2 = png[num6 + 8];
				num3 = png[num6 + 9];
				num4 = png[num6 + 12];
				continue;
			case "IDAT":
				memoryStream.Write(png, num6, num5);
				continue;
			default:
				continue;
			case "IEND":
				break;
			}
			break;
		}
		if (num2 != 8 || num4 != 0 || (num3 != 2 && num3 != 6) || width <= 0 || height <= 0)
		{
			return null;
		}
		int num7 = ((num3 == 6) ? 4 : 3);
		int num8 = width * num7;
		byte[] array = new byte[height * (num8 + 1)];
		memoryStream.Position = 0L;
		using (ZLibStream zLibStream = new ZLibStream(memoryStream, CompressionMode.Decompress))
		{
			int num9;
			for (int i = 0; i < array.Length; i += num9)
			{
				num9 = zLibStream.Read(array, i, array.Length - i);
				if (num9 <= 0)
				{
					return null;
				}
			}
		}
		byte[] array2 = new byte[num8];
		byte[] array3 = new byte[num8];
		byte[] array4 = new byte[width * height * 4];
		for (int j = 0; j < height; j++)
		{
			int num10 = array[j * (num8 + 1)];
			Buffer.BlockCopy(array, j * (num8 + 1) + 1, array2, 0, num8);
			for (int k = 0; k < num8; k++)
			{
				int num11 = ((k >= num7) ? array2[k - num7] : 0);
				int num12 = array3[k];
				int c = ((k >= num7) ? array3[k - num7] : 0);
				byte[] array5 = array2;
				int num13 = k;
				array5[num13] = num10 switch
				{
					1 => (byte)(array2[k] + num11), 
					2 => (byte)(array2[k] + num12), 
					3 => (byte)(array2[k] + (num11 + num12 >> 1)), 
					4 => (byte)(array2[k] + Paeth(num11, num12, c)), 
					_ => array2[k], 
				};
			}
			for (int l = 0; l < width; l++)
			{
				int num14 = (j * width + l) * 4;
				int num15 = l * num7;
				array4[num14] = array2[num15];
				array4[num14 + 1] = array2[num15 + 1];
				array4[num14 + 2] = array2[num15 + 2];
				array4[num14 + 3] = ((num7 == 4) ? array2[num15 + 3] : byte.MaxValue);
			}
			byte[] array6 = array2;
			array2 = array3;
			array3 = array6;
		}
		return array4;
	}

	public static byte[] Shrink(byte[] rgba, int w, int h, int factor, out int nw, out int nh)
	{
		nw = w / factor;
		nh = h / factor;
		byte[] array = new byte[nw * nh * 4];
		int num = factor * factor;
		for (int i = 0; i < nh; i++)
		{
			for (int j = 0; j < nw; j++)
			{
				int num2 = 0;
				int num3 = 0;
				int num4 = 0;
				for (int k = 0; k < factor; k++)
				{
					for (int l = 0; l < factor; l++)
					{
						int num5 = ((i * factor + k) * w + j * factor + l) * 4;
						int num6 = rgba[num5 + 3];
						num2 += (rgba[num5] * num6 + 20 * (255 - num6)) / 255;
						num3 += (rgba[num5 + 1] * num6 + 26 * (255 - num6)) / 255;
						num4 += (rgba[num5 + 2] * num6 + 32 * (255 - num6)) / 255;
					}
				}
				int num7 = (i * nw + j) * 4;
				array[num7] = (byte)(num2 / num);
				array[num7 + 1] = (byte)(num3 / num);
				array[num7 + 2] = (byte)(num4 / num);
				array[num7 + 3] = byte.MaxValue;
			}
		}
		return array;
	}

	private static int Paeth(int a, int b, int c)
	{
		int num = a + b - c;
		int num2 = Math.Abs(num - a);
		int num3 = Math.Abs(num - b);
		int num4 = Math.Abs(num - c);
		if (num2 > num3 || num2 > num4)
		{
			if (num3 > num4)
			{
				return c;
			}
			return b;
		}
		return a;
	}
}
