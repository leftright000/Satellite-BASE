using Sandbox;

// Visual response to host shot timestamps. Sample at render time, without
// integrating transforms or adding any random offsets to the firing direction.
internal sealed class SatelliteMountImpulse
{
	private readonly float[] _shots = new float[6];
	private readonly float[] _sides = new float[6];
	private int _cursor, _length;
	private float _latest = -100f;
	internal float Stroke, Rock, Twist, Metal, Sway, Flutter, Return;
	internal bool Active;
	internal int Channel;
	private GameObject _parent, _grips, _plate, _sight, _rack, _band, _tubes;

	private static float Smooth( float x )
	{
		x = MathX.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	// Starts at zero, with a finite tail and exact rest pose even at low FPS.
	internal static float Ring( float age, float hz, float duration )
	{
		if ( age <= 0f || age >= duration ) return 0f;
		float fade = 1f - age / duration;
		return Rotation.FromYaw( age * (360f * hz) ).Forward.y * fade * fade;
	}

	internal static float Slide( float age, float attack, float finish )
	{
		if ( age <= 0f || age >= finish ) return 0f;
		return Smooth( age / attack ) * Smooth( (finish - age) / (finish - attack) );
	}

	private void Bind( SatelliteGroundWeapon gun )
	{
		_parent = gun.Cradle;
		_grips = _plate = _sight = _rack = _band = _tubes = null;
		foreach ( var part in _parent.Children )
		{
			switch ( part.Name )
			{
				case "gun_grips": _grips = part; break;
				case "gun_sight": _sight = part; break;
				case "gun_band": _band = part; break;
				case "gun_tube": if ( gun.Kind == 1 ) _tubes = part; break;
			}
		}
		foreach ( var part in gun.Traverse.Children )
		{
			if ( part.Name == "yaw_shield" || part.Name == "yaw_back" ) _plate = part;
			if ( part.Name == "yaw_spares" || (part.Name == "yaw_controls" && !_rack.IsValid()) ) _rack = part;
		}
	}

	internal void Sample( SatelliteGroundWeapon gun, int capacity, float interval )
	{
		float age = Time.Now - gun.FiredAt;
		bool heavy = gun.Kind == 3, mortar = gun.Kind == 2, aa = gun.Kind == 1, ags = gun.Variant == 8;
		bool wasActive = Active;
		Active = age >= 0f && age < (heavy ? .86f : mortar ? .56f : .45f);
		if ( !Active && !wasActive ) return;
		if ( !_parent.IsValid() || _parent != gun.Cradle ) Bind( gun );
		Stroke = Rock = Twist = Metal = Sway = Flutter = Return = 0f;
		if ( !Active ) { _length = 0; _latest = -100f; return; }
		if ( _latest != gun.FiredAt )
		{
			if ( gun.FiredAt < _latest || gun.FiredAt - _latest > .46f ) _length = 0;
			_latest = gun.FiredAt;
			Channel = (capacity - gun.Rounds + 3) % 4;
			_shots[_cursor] = _latest;
			_sides[_cursor] = gun.Variant == 10 ? (Channel == 0 || Channel == 3 ? 1f : -1f)
				: aa && gun.Variant != 9 ? (gun.Rounds % 2 == 0 ? 1f : -1f)
				: Rotation.FromYaw( gun.Rounds * 137.5f ).Forward.y;
			_cursor = (_cursor + 1) % _shots.Length;
			if ( _length < _shots.Length ) ++_length;
		}
		float finish = heavy ? .445f : mortar ? .285f : ags ? .217f : MathX.Clamp( interval * .94f, .069f, .158f );
		float attack = heavy ? .048f : mortar ? .021f : ags ? .028f : .014f;
		Stroke = Slide( age, attack, finish );
		float rate = heavy ? 4.7f : mortar ? 6.7f : aa ? 7.6f : ags ? 6.4f : 9.8f;
		float decay = heavy ? .59f : mortar ? .45f : aa ? .32f : .245f;
		for ( int j = 0; j < _length; ++j )
		{
			int i = (_cursor + _shots.Length - 1 - j) % _shots.Length;
			float a = Time.Now - _shots[i];
			if ( a >= .86f ) break;
			float side = _sides[i];
			// Mount flex, lateral torsion, hardware chatter and the much slower
			// motion of the hanging belt all keep ringing across the next shot.
			Rock += Ring( a, rate, decay ) * (1f + side * .11f);
			Twist += Ring( a - .006f, rate * .78f, decay * 1.15f ) * side;
			Metal += Ring( a - .009f, heavy ? 12.2f : 14.6f, heavy ? .275f : .168f );
			if ( !heavy && !mortar )
			{
				Sway += Ring( a - .017f, 5.4f, .425f ) * (1f + side * .22f);
				Flutter += Ring( a - .032f, 8.3f, .318f );
			}
			Return += Ring( a - finish * .91f, heavy ? 7.3f : 11.6f, heavy ? .42f : .182f );
		}
	}

	// These are rigid render children with pivots authored in mount space.
	// They get independent, shallow angular play. Feet and seats never move.
	internal void Details( float sightDamping )
	{
		if ( !Active && !_reset ) return;
		_reset = Active;
		if ( _grips.IsValid() ) _grips.LocalRotation = new Angles( Metal * .31f, Twist * .24f, Sway * .35f ).ToRotation();
		if ( _sight.IsValid() ) _sight.LocalRotation = Rotation.FromPitch( Metal * .22f * sightDamping );
		if ( _plate.IsValid() ) _plate.LocalRotation = new Angles( Rock * .32f, Metal * .21f, Twist * .38f ).ToRotation();
		if ( _rack.IsValid() ) _rack.LocalRotation = Rotation.FromRoll( (Sway + Metal) * .32f );
		if ( _band.IsValid() ) _band.LocalRotation = Rotation.FromRoll( Metal * .25f );
		if ( _tubes.IsValid() )
		{
			// The two Twin barrels are braced together at 45 degrees in the mesh.
			_tubes.LocalPosition = new Vector3( -.7071f, 0, -.7071f ) * (.61f * Stroke - .116f * Return);
			_tubes.LocalRotation = Rotation.FromYaw( Twist * .12f );
		}
	}
	private bool _reset;
}
