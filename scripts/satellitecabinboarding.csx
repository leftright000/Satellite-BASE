using Sandbox;

internal static class SatelliteCabinBoarding
{
	internal static float Ease( float age, float from, float to )
	{
		var t = MathX.Clamp( (age - from) / (to - from), 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	internal static float Door( float age ) => Ease( age, .04f, .52f ) * (1f - Ease( age, 1.44f, 1.92f ));

	internal static Vector3 Feet( float age, Vector3 seat )
	{
		var approach = new Vector3( 84f, 61f, -44f );
		var step = new Vector3( 86f, 42f, -10f );
		var sill = new Vector3( 87f, 22f, 17f );
		if ( age < .80f ) return Vector3.Lerp( approach, step, Ease( age, .35f, .80f ) );
		if ( age < 1.12f ) return Vector3.Lerp( step, sill, Ease( age, .80f, 1.12f ) );
		return Vector3.Lerp( sill, seat, Ease( age, 1.12f, 1.50f ) );
	}

	internal static float Facing( float age ) => -92f * (1f - Ease( age, .90f, 1.48f ));
	internal static float Duck( float age ) => Ease( age, .67f, 1.05f ) * (1f - Ease( age, 1.20f, 1.51f ));
}
