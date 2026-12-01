using System;
using System.Collections.Generic;
using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal sealed class FlightPath
{
	private readonly List<Vector3D> _p = new List<Vector3D>();

	private readonly List<double> _s = new List<double>();

	private readonly List<float> _v = new List<float>();

	public double Length
	{
		get
		{
			if (_s.Count <= 0)
			{
				return 0.0;
			}
			List<double> s = _s;
			return s[s.Count - 1];
		}
	}

	public int Count => _p.Count;

	public Vector3D Point(int i)
	{
		return _p[i];
	}

	public double Distance(int i)
	{
		return _s[i];
	}

	public FlightPath(IReadOnlyList<Vector3D> waypoints, float startSpeed, float cruise, float accel, float brake, float maxLateral)
	{
		IReadOnlyList<Vector3D> w = waypoints;
		int n = w.Count;
		for (int i = 0; i < n - 1; i++)
		{
			Vector3D p = Pt(i - 1);
			Vector3D vector3D = Pt(i);
			Vector3D vector3D2 = Pt(i + 1);
			Vector3D p2 = Pt(i + 2);
			int num = Math.Max(4, (int)(M.Len(vector3D2 - vector3D) / 2.0));
			for (int j = ((i != 0) ? 1 : 0); j <= num; j++)
			{
				_p.Add(CentripetalCatmullRom(p, vector3D, vector3D2, p2, (double)j / (double)num));
			}
			Vector3D Pt(int num5)
			{
				if (num5 >= 0)
				{
					if (num5 < n)
					{
						return w[num5];
					}
					return w[n - 1] + (w[n - 1] - w[n - 2]);
				}
				return w[0] + (w[0] - w[1]);
			}
		}
		_s.Add(0.0);
		for (int k = 1; k < _p.Count; k++)
		{
			_s.Add(_s[k - 1] + M.Len(_p[k] - _p[k - 1]));
		}
		float[] array = new float[_p.Count];
		for (int l = 0; l < _p.Count; l++)
		{
			float num2 = Curvature(l);
			array[l] = ((num2 > 1E-05f) ? MathF.Min(cruise, MathF.Sqrt(maxLateral / num2)) : cruise);
		}
		array[0] = MathF.Min(array[0], startSpeed);
		for (int m = 1; m < array.Length; m++)
		{
			array[m] = MathF.Min(array[m], MathF.Sqrt(array[m - 1] * array[m - 1] + 2f * accel * (float)(_s[m] - _s[m - 1])));
		}
		array[^1] = 0f;
		for (int num3 = array.Length - 2; num3 >= 0; num3--)
		{
			array[num3] = MathF.Min(array[num3], MathF.Sqrt(array[num3 + 1] * array[num3 + 1] + 2f * brake * (float)(_s[num3 + 1] - _s[num3])));
		}
		for (int num4 = 0; num4 < array.Length - 1; num4++)
		{
			array[num4] = MathF.Max(array[num4], 0.8f);
		}
		_v.AddRange(array);
	}

	public (Vector3D Pos, Vector3 Dir, float Speed) At(double s)
	{
		s = Math.Clamp(s, 0.0, Length);
		int num = _s.BinarySearch(s);
		if (num < 0)
		{
			num = ~num;
		}
		num = Math.Clamp(num, 1, _p.Count - 1);
		double num2 = _s[num] - _s[num - 1];
		double num3 = ((num2 > 1E-06) ? ((s - _s[num - 1]) / num2) : 0.0);
		Vector3D item = _p[num - 1] + (_p[num] - _p[num - 1]) * num3;
		Vector3 item2 = M.Norm(M.Sub(_p[num], _p[num - 1]));
		float item3 = _v[num - 1] + (_v[num] - _v[num - 1]) * (float)num3;
		return (Pos: item, Dir: item2, Speed: item3);
	}

	public double Project(Vector3D p, double from, double window)
	{
		int num = _s.BinarySearch(from);
		if (num < 0)
		{
			num = Math.Max(0, ~num - 1);
		}
		double val = from;
		double num2 = double.MaxValue;
		for (int i = num; i < _p.Count - 1 && _s[i] <= from + window; i++)
		{
			Vector3D vector3D = _p[i];
			Vector3 vector = M.Sub(_p[i + 1], vector3D);
			float num3 = Vector3.Dot(vector, vector);
			float num4 = ((num3 > 1E-06f) ? Math.Clamp(Vector3.Dot(M.Sub(p, vector3D), vector) / num3, 0f, 1f) : 0f);
			Vector3D vector3D2 = vector3D + M.D(vector * num4);
			double num5 = M.Len(p - vector3D2);
			if (num5 < num2)
			{
				num2 = num5;
				val = _s[i] + (_s[i + 1] - _s[i]) * (double)num4;
			}
		}
		return Math.Max(val, from);
	}

	private float Curvature(int i)
	{
		if (i <= 0 || i >= _p.Count - 1)
		{
			return 0f;
		}
		Vector3 vector = M.Sub(_p[i], _p[i - 1]);
		Vector3 vector2 = M.Sub(_p[i + 1], _p[i]);
		float num = M.Len(vector);
		float num2 = M.Len(vector2);
		if (num < 0.0001f || num2 < 0.0001f)
		{
			return 0f;
		}
		return MathF.Acos(Math.Clamp(Vector3.Dot(vector, vector2) / (num * num2), -1f, 1f)) / (0.5f * (num + num2));
	}

	private static Vector3D CentripetalCatmullRom(Vector3D p0, Vector3D p1, Vector3D p2, Vector3D p3, double u)
	{
		double num = 0.0;
		double num2 = Knot(num, p0, p1);
		double num3 = Knot(num2, p1, p2);
		double num4 = Knot(num3, p2, p3);
		double num5 = num2 + (num3 - num2) * u;
		Vector3D vector3D = p0 * ((num2 - num5) / (num2 - num)) + p1 * ((num5 - num) / (num2 - num));
		Vector3D vector3D2 = p1 * ((num3 - num5) / (num3 - num2)) + p2 * ((num5 - num2) / (num3 - num2));
		Vector3D vector3D3 = p2 * ((num4 - num5) / (num4 - num3)) + p3 * ((num5 - num3) / (num4 - num3));
		Vector3D vector3D4 = vector3D * ((num3 - num5) / (num3 - num)) + vector3D2 * ((num5 - num) / (num3 - num));
		Vector3D vector3D5 = vector3D2 * ((num4 - num5) / (num4 - num2)) + vector3D3 * ((num5 - num2) / (num4 - num2));
		return vector3D4 * ((num3 - num5) / (num3 - num2)) + vector3D5 * ((num5 - num2) / (num3 - num2));
		static double Knot(double t, Vector3D a, Vector3D b)
		{
			return t + Math.Max(Math.Sqrt(M.Len(b - a)), 0.001);
		}
	}
}
