using Sandbox;

// Visual mechanism only. Ports and travel stops belong to the individual model.
// One cycle follows the same host clock as the loading shell and spent casing.
internal sealed class SatelliteMountedBreech
{
	private GameObject _cradle, _bound;
	private GameObject _lever, _slide, _swing;
	private Vector3 _at, _travel;
	private void Slide( GameObject parent, string part, Vector3 at, Vector3 travel )
	{
		_at = at;
		_travel = travel;
		_slide = SatelliteAmmoBelt.Fit( parent, part, at );
	}
	private void Swing( string part, Vector3 at )
	{
		SatelliteAmmoBelt.Swap( _cradle, "barrel", part + "_body" );
		_swing = SatelliteAmmoBelt.Fit( _cradle, part + "_lid", at );
	}
	private readonly Vector3[] _ports = new Vector3[4];
	private int _count, _slot;
	private void Install( Vector3 at, GameObject carriage = null )
	{
		_ports[_count++] = at;
		if ( carriage.IsValid() ) _cradle = carriage;
	}
	private void Bind( SatelliteGroundWeapon gun )
	{
		_bound = _cradle = gun.Cradle;
		_lever = _slide = _swing = null;
		_count = 0;
		if ( gun.Rig == "pak40" )
		{
			SatelliteAmmoBelt.Swap( _cradle, "barrel", "pa_body" );
			_lever = SatelliteAmmoBelt.Fit( _cradle, "pa_lid", new Vector3( -17.01f, -6.49f, 6.12f ) );
			Slide( _cradle, "pa_slide", new Vector3( -27.37f, 0, 0 ), Vector3.Left * 7.8f );
			Install( new Vector3( -33.45f,0,0 ) );
			return;
		}
		if ( gun.Kind == 1 )
		{
			if ( gun.Variant == 9 ) Install( new Vector3( -32.1f, 0, -1.58f ) );
			else if ( gun.Variant == 10 )
			{
				for ( int i = 0; i < 4; ++i )
					Install( new Vector3( -19.3f, i == 0 || i == 3 ? 19.98f : -19.98f, i == 0 || i == 2 ? -8.92f : 9.34f ) );
			}
			else
			{
				// Twin's paired ejection chutes sit on the traversing rear housing.
				Install( new Vector3( -34.42f, -5.2f, -6.69f ), gun.Traverse );
				Install( new Vector3( -34.42f,  5.2f, -6.69f ), gun.Traverse );
			}
			return;
		}
		// Moving pieces retain the source mesh UVs and pivot about the model's own hinge.
		switch ( gun.Rig )
		{
			// CC BY 4.0, Lukas Bobor https://sketchfab.com/3d-models/4ee955fda8db4a2ea9e6a5fe7beded21
			case "field": Swing( "fg", new Vector3( -32.32f, -5.7f, 0 ) ); break;
			// CC BY 4.0, Zanderart https://sketchfab.com/3d-models/c5ca6e1fa2dd4bda8138c0d3bf446147
			case "bl8": Swing( "bl", new Vector3( -40, -12, -2.36f ) ); break;
			case "how155":
				SatelliteAmmoBelt.Fit( _cradle, "how_throat", new Vector3( -28.82f, 0, -.92f ) );
				Slide( _cradle, "how_insert", new Vector3( -29.82f, 0, -.92f ), Vector3.Left * 6.87f );
				break;
			case "zis3":
				Slide( _cradle, "zs_insert", new Vector3( -15, 0, -.63f ), Vector3.Left * 5.2f );
				break;
			default:
				if ( gun.Variant == 7 )
					Slide( gun.Tube.IsValid() ? gun.Tube : _cradle, "fz_insert", new Vector3( -40.5f, 0, 0 ), Vector3.Down * 5.84f );
				else if ( gun.Kind == 3 && gun.Variant == 0 && string.IsNullOrEmpty( gun.Rig ) )
					Slide( _cradle, "dt_insert", new Vector3( -31.3f, 0, .52f ), Vector3.Down * 7.6f );
				break;
		}
		var radius = gun.RoundScale > 0f ? 2.56f * gun.RoundScale : gun.Variant == 7 ? 1.77f : 2.14f;
		var face = gun.Rig switch
		{
			"bl8" => -43.6f,
			"field" => -34.4f,
			"how155" => -31.3f,
			"zis3" => -18.9f,
			_ => gun.Variant == 7 ? -44f : gun.EjectionPort.LengthSquared > 0f ? gun.EjectionPort.x : -34.15f
		};
		Install( new Vector3( face - radius * .53f, gun.Muzzle.y, gun.Muzzle.z ) );
	}

	private static float Ease( float x )
	{
		x = MathX.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	internal void Update( SatelliteGroundWeapon gun, float reload, int capacity )
	{
		if ( !gun.Cradle.IsValid() ) return;
		if ( !_bound.IsValid() || _bound != gun.Cradle ) Bind( gun );
		if ( _count == 0 ) return;
		_slot = (capacity - gun.Rounds + _count - 1) % _count;
		if ( _slot < 0 ) _slot = 0;
		if ( !_slide.IsValid() && !_swing.IsValid() ) return;
		float age = Time.Now - gun.FiredAt;
		float lift = age >= 0 && age < .73f ? Ease( (age - .085f) / .205f ) : Ease( reload / .103f );
		lift *= Ease( (.938f - reload) / .086f );
		var pulse = gun.Impulse;
		float opening = SatelliteMountImpulse.Ring( age - .286f, 9.7f, .29f );
		float seat = reload > .938f ? SatelliteMountImpulse.Ring( reload - .938f, 31f, .062f ) : 0f;
		var rattle = (pulse.Metal + .48f * pulse.Return) + opening * .8f + seat * .62f;
		if ( _slide.IsValid() ) _slide.LocalPosition = _at + _travel * (lift + .016f * rattle);
		if ( _lever.IsValid() ) _lever.LocalRotation = Rotation.FromPitch( -49f * lift + 2.85f * rattle );
		if ( _swing.IsValid() ) _swing.LocalRotation = Rotation.FromYaw( 98f * lift - 1.84f * rattle );
	}

	internal Vector3 Port( Vector3 fallback ) =>
		_count > 0 && _cradle.IsValid() ? _cradle.WorldPosition + _cradle.WorldRotation * _ports[_slot] : fallback;
}
