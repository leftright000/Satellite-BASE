using Sandbox;

/// <summary>Optional local animation for the rotor, propeller, or other child of a visual prefab.</summary>
[Title( "Satellite Visual Spinner" ), Icon( "rotate_right" )]
public sealed class SatelliteVisualSpinner : Component
{
	[Property] public Vector3 LocalAxis { get; set; } = Vector3.Up;
	[Property] public float DegreesPerSecond { get; set; } = 960f;
	private Rotation _rest;
	private TimeSince _age;

	protected override void OnStart()
	{
		_rest = LocalRotation;
		_age = 0f;
	}

	protected override void OnUpdate()
	{
		if ( IsProxy || !float.IsFinite( LocalAxis.LengthSquared ) || LocalAxis.LengthSquared < 0.001f || !float.IsFinite( DegreesPerSecond ) ) return;
		var speed = MathX.Clamp( DegreesPerSecond, -4000f, 4000f );
		LocalRotation = _rest * Rotation.FromAxis( LocalAxis.Normal, (speed * (float)_age) % 360f );
	}
}
