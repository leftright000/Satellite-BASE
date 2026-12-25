using Sandbox;

public sealed class SatelliteEffectFit
{
	public Vector3 Center;
	public Vector3 Radius;
}

// A connected empty box from the source towards one visual lobe. Each sweep
// extrudes the WHOLE previous cross-section, not just a ray through its centre.
// The renderer clips its bounds to this space rather than moving its centre
// through a thin partition. No gameplay cloud or physics object is involved.
public sealed class SatelliteEffectEnvelope
{
	public Vector3 Min, Max;
	// The last requested parcel bounds are separate from the collision-clipped
	// envelope. A floor can keep Min above a card's lower edge; that is a valid
	// clipped fit, not proof that the whole envelope must be reprobed next tick.
	public Vector3 RequestedMin, RequestedMax;
	public bool Open;
	private readonly SatelliteEffectFit _fit = new();

	public void Probe( Scene scene, Vector3 source, Vector3 target, Vector3 radii )
	{
		var delta = target - source;
		var low = delta - radii;
		var high = delta + radii;
		Min = source - Vector3.One;
		Max = source + Vector3.One;
		RequestedMin = target - radii;
		RequestedMax = target + radii;
		Open = true;
		// Resolve the dominant direction first: a long low ribbon along a
		// wall can still expand along its length before being pinched sideways.
		var xFirst = delta.x * delta.x >= delta.y * delta.y;
		var a = xFirst ? Vector3.Forward : Vector3.Left;
		var b = xFirst ? Vector3.Left : Vector3.Forward;
		Grow( scene, a, xFirst ? high.x : high.y );
		Grow( scene, -a, xFirst ? -low.x : -low.y );
		Grow( scene, b, xFirst ? high.y : high.x );
		Grow( scene, -b, xFirst ? -low.y : -low.x );
		Grow( scene, Vector3.Up, high.z );
		Grow( scene, Vector3.Down, -low.z );
	}

	private void Grow( Scene scene, Vector3 axis, float distance )
	{
		if ( !Open || distance <= 1f ) return;
		var center = (Min + Max) * .5f;
		var half = (Max - Min) * .5f;
		var sweep = axis * (distance - 1f);
		var trace = scene.Trace.Box( new BBox( -half, half ), center, center + sweep )
			.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
		// The seed is intentionally close to the ground. If a later, enlarged
		// sweep begins solid because its lower face reaches the floor, stop only
		// this side of the envelope; the free lateral and upward space remains
		// usable for the visible plume.
		if ( trace.StartedSolid ) return;
		if ( trace.Hit ) sweep = axis * MathX.Clamp( Vector3.Dot( trace.EndPosition - center, axis ) - 1f, 0f, distance - 1f );
		if ( axis.x + axis.y + axis.z < 0f ) Min += sweep;
		else Max += sweep;
	}

	public SatelliteEffectFit Fit( Vector3 wanted, Vector3 radius )
	{
		var lo = wanted - radius;
		var hi = wanted + radius;
		// A lobe touching a wall compresses at that wall; it never reappears
		// on the far side, even when the nominal endpoint is entirely blocked.
		lo = new Vector3( MathX.Clamp( lo.x, Min.x, Max.x ), MathX.Clamp( lo.y, Min.y, Max.y ), MathX.Clamp( lo.z, Min.z, Max.z ) );
		hi = new Vector3( MathX.Clamp( hi.x, Min.x, Max.x ), MathX.Clamp( hi.y, Min.y, Max.y ), MathX.Clamp( hi.z, Min.z, Max.z ) );
		var center = (lo + hi) * .5f;
		var fitted = (hi - lo) * .5f;
		// Small smoke/gas lobes are intentional silhouettes, not invalid bounds.
		// Reject only collapsed intersections; a one-unit cutoff erased most of
		// the designed low-profile CS and M18 variants even in open space.
		if ( !Open || fitted.x < .04f || fitted.y < .04f || fitted.z < .04f ) return null;
		_fit.Center = center;
		_fit.Radius = fitted;
		return _fit;
	}
}
