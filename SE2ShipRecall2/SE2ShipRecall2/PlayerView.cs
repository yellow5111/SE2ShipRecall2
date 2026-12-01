using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal sealed record PlayerView(Vector3D Position, Vector3 Velocity, Vector3 Gravity, float AirDensity, Vector3 CameraForward, Vector3 CameraUp, Vector3 CharacterUp)
{
	public float G => M.Len(Gravity);

	public Vector3 Up
	{
		get
		{
			if (!(G > 0.01f))
			{
				return M.Norm(CameraUp);
			}
			return M.Norm(-Gravity);
		}
	}
}
