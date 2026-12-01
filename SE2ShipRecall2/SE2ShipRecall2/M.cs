using System;
using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal static class M
{
	public static readonly Vector3 Right = new Vector3(1f, 0f, 0f);

	public static readonly Vector3 Up = new Vector3(0f, 1f, 0f);

	public static readonly Vector3 Forward = new Vector3(0f, 0f, -1f);

	public static float Len(Vector3 v)
	{
		return MathF.Sqrt(Vector3.Dot(v, v));
	}

	public static double Len(Vector3D v)
	{
		return Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
	}

	public static Vector3 Norm(Vector3 v)
	{
		float num = Len(v);
		if (!(num > 1E-06f))
		{
			return Vector3.Zero;
		}
		return v * (1f / num);
	}

	public static Vector3 ClampLen(Vector3 v, float max)
	{
		float num = Len(v);
		if (!(num > max) || !(num > 1E-06f))
		{
			return v;
		}
		return v * (max / num);
	}

	public static Vector3 F(Vector3D v)
	{
		return new Vector3((float)v.X, (float)v.Y, (float)v.Z);
	}

	public static Vector3D D(Vector3 v)
	{
		return new Vector3D(v.X, v.Y, v.Z);
	}

	public static Vector3 Sub(Vector3D a, Vector3D b)
	{
		return new Vector3((float)(a.X - b.X), (float)(a.Y - b.Y), (float)(a.Z - b.Z));
	}

	public static Vector3D Add(Vector3D a, Vector3 b)
	{
		return new Vector3D(a.X + (double)b.X, a.Y + (double)b.Y, a.Z + (double)b.Z);
	}

	public static Vector3 Rotate(Quaternion q, Vector3 v)
	{
		return Vector3.Transform(v, q);
	}

	public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
	{
		return a + (b - a) * t;
	}

	public static Vector3 Flatten(Vector3 v, Vector3 n)
	{
		return v - n * Vector3.Dot(v, n);
	}

	public static Quaternion Mul(Quaternion a, Quaternion b)
	{
		return new Quaternion(a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y, a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X, a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W, a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);
	}

	public static Quaternion Inv(Quaternion q)
	{
		return new Quaternion(0f - q.X, 0f - q.Y, 0f - q.Z, q.W);
	}

	public static Vector3 ToRotationVector(Quaternion q)
	{
		if (q.W < 0f)
		{
			q = new Quaternion(0f - q.X, 0f - q.Y, 0f - q.Z, 0f - q.W);
		}
		float num = Math.Clamp(q.W, -1f, 1f);
		float num2 = 2f * MathF.Acos(num);
		float num3 = MathF.Sqrt(Math.Max(0f, 1f - num * num));
		if (num3 < 1E-05f)
		{
			return new Vector3(q.X, q.Y, q.Z) * 2f;
		}
		return new Vector3(q.X, q.Y, q.Z) * (num2 / num3);
	}

	public static Quaternion Align(Vector3 localFwd, Vector3 localUp, Vector3 worldFwd, Vector3 worldUp)
	{
		Quaternion a = Quaternion.CreateFromForwardUp(worldFwd, worldUp);
		Quaternion q = Quaternion.CreateFromForwardUp(localFwd, localUp);
		return Quaternion.Normalize(Mul(a, Inv(q)));
	}

	public static Vector3 AxisVector(int dir)
	{
		return dir switch
		{
			0 => new Vector3(1f, 0f, 0f), 
			1 => new Vector3(-1f, 0f, 0f), 
			2 => new Vector3(0f, 1f, 0f), 
			3 => new Vector3(0f, -1f, 0f), 
			4 => new Vector3(0f, 0f, 1f), 
			_ => new Vector3(0f, 0f, -1f), 
		};
	}

	public static int Opposite(int dir)
	{
		return dir ^ 1;
	}

	public static int NearestDir(Vector3 v)
	{
		float num = MathF.Abs(v.X);
		float num2 = MathF.Abs(v.Y);
		float num3 = MathF.Abs(v.Z);
		if (num >= num2 && num >= num3)
		{
			return (!(v.X >= 0f)) ? 1 : 0;
		}
		if (num2 >= num3)
		{
			if (!(v.Y >= 0f))
			{
				return 3;
			}
			return 2;
		}
		if (!(v.Z >= 0f))
		{
			return 5;
		}
		return 4;
	}

	public static bool Finite(Vector3 v)
	{
		if (float.IsFinite(v.X) && float.IsFinite(v.Y))
		{
			return float.IsFinite(v.Z);
		}
		return false;
	}
}
