using Keen.VRage.Library.Mathematics;

namespace SE2ShipRecall2;

internal sealed record ShipFx(Vector3D Com, Vector3 Velocity, float Radius, bool Wash, Vector3D WashPoint, float WashStrength, int Thumps, int Bursts);
