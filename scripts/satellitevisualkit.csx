using Sandbox;

/// <summary>Scene-local presentation overrides for one of the five built-in support calls.</summary>
[Title( "Satellite Visual Kit" ), Icon( "extension" )]
public sealed class SatelliteVisualKit : Component
{
	[Property] public SatelliteCall SupportSlot { get; set; } = SatelliteCall.Bombing;
	[Property] public int Priority { get; set; }
	[Property] public PrefabFile AircraftVisual { get; set; }
	[Property] public Model ProjectileModel { get; set; }
	[Property] public float ProjectileLength { get; set; }
	[Property] public bool OverrideBayOffset { get; set; }
	[Property] public Vector3 BayOffset { get; set; } = new Vector3( 48f, 0f, -76f );

	internal Vector3 ResolveBayOffset( Vector3 fallback )
	{
		if ( SupportSlot != SatelliteCall.Bombing || !AircraftVisual.IsValid() || !OverrideBayOffset || !float.IsFinite( BayOffset.LengthSquared ) ) return fallback;
		return BayOffset.LengthSquared <= 400f * 400f ? BayOffset : fallback;
	}
}
