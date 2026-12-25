using Sandbox;
using Sandbox.Npcs;

// Local rendering follows the same fixed ground samples and impact clock as host damage.
public sealed class SatelliteNapalm : Component
{
	private const float Lifetime = 16f;
	private const int Columns = 19;
	private const int MainPatches = Columns * 5;
	private const int Patches = MainPatches + 14;
	private readonly float[] _radius = new float[Patches];
	private const float Separation = 108f;
	private const float BurnRadius = 84f;
	internal const float Scale = SatelliteBombField.FireScale;
	// Includes the furthest offset splash and the vertical ground probes.
	private const float OuterRadius = 1390f * Scale;
	private readonly Vector3[] _points = new Vector3[Patches];
	private readonly float[] _start = new float[Patches];
	private readonly float[] _end = new float[Patches];
	private SatelliteBombField _impact;
	private int _count;
	private float _nextDamage = .3f;
	private float _nextChill;
	private int _quenched;
	private readonly bool[] _extinguished = new bool[Patches];
	internal int Quenched => _quenched;
	internal bool Extinguished( int i ) => _extinguished[i];
	internal float Heat => _count==0 ? 0f : 1f-(float)_quenched/_count;
	internal float Haze { get; private set; } = 1f;
	internal int PatchCount => _count;
	internal Vector3 Patch( int i ) => _points[i];
	internal float Start( int i ) => _start[i];
	internal float End( int i ) => _end[i];
	internal float Size( int i ) => _radius[i];

	protected override void OnStart()
	{
		_impact = GetComponent<SatelliteBombField>();
		if ( !_impact.IsValid() ) return;
		var seed = (int)(_impact.StartedAt * 37f) % 360;
		var origin = WorldPosition + Vector3.Up * 12f;
		for ( int i = 0; i < Patches; i++ )
		{
			// Each row traverses the whole strip. Stagger columns to avoid gaps at low LOD.
			var row = i / Columns;
			var column = (i * 7) % Columns - Columns / 2;
			var lane = row == 0 ? 0 : (row % 2 == 1 ? 1 : -1) * ((row + 1) / 2);
			var stagger = row == 0 ? 0f : (row % 2 == 0 ? -30f : 30f);
			var along = column * Separation + stagger + ((i * 43) % 29) - 14f;
			var across = lane * 96f + ((i * 29) % 35) - 17f;
			var satellite = i >= MainPatches;
			var id = i - MainPatches;
			var radius = BurnRadius;
			if ( satellite )
			{
				along = (id % 7 - 3) * 340f + Rotation.FromYaw( seed + id * 139f ).Forward.x * 91f;
				across = (id < 7 ? 1f : -1f) * (376f + Rotation.FromYaw( seed + id * 221f ).Forward.x * 163f);
				radius = 24f + (id * 29 + seed) % 39;
			}
			else
			{
				var wave = Rotation.FromYaw( column * 81f + (lane < 0 ? 120f : 0f) ).Forward.x;
				var taper = column * column / 81f;
				across *= 1f + .38f * wave - taper * .57f;
				across += Rotation.FromYaw( column * 47f ).Forward.x * 46f;
			}
			var offset = (WorldRotation.Forward * along + WorldRotation.Left * across) * Scale;
			var hit = Scene.Trace.Ray( origin + offset + Vector3.Up * 90f, origin + offset - Vector3.Up * 144f )
				.IgnoreDynamic().WithoutTags( "player", "npc", "trigger", "sky", "satellite_fx", "water" ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .56f ) continue;
			var point = hit.EndPosition + Vector3.Up * 2f;
			if ( Blocked( origin, point + Vector3.Up * 5f ) ) continue;
			_radius[_count] = radius * Scale;
			_points[_count] = point;
			float travel = offset.Length / Scale;
			_start[_count] = satellite ? .48f + travel * .00096f + radius * .004f : travel * .00087f;
			_end[_count] = satellite ? 9f + radius * .075f : Lifetime - 1.4f - row * .38f - (i * 13 % 9) * .17f;
			_count++;
		}
	}

	private bool Blocked( Vector3 from, Vector3 to )
	{
		var trace = Scene.Trace.Ray( from, to ).IgnoreDynamic().WithoutTags( "player", "npc", "trigger", "satellite_fx" ).Run();
		return trace.Hit || trace.StartedSolid;
	}

	// Stop only patches reached by the frost front. A wall can protect part of the strip.
	private void Quench( float age )
	{
		foreach ( var cold in Scene.GetAllComponents<SatelliteBombField>() )
		{
			if ( !cold.Active || cold.Kind!=StBomb.Frost || cold.Age>=6.7f ||
				(cold.WorldPosition-WorldPosition).Length>cold.Range+OuterRadius ) continue;
			for ( int i=0; i<_count; ++i )
			{
				if ( age>=_end[i] || age<_start[i] ) continue;
				var point=_points[i]+Vector3.Up*6f;
				if ( cold.Ice((cold.WorldPosition-point).Length,cold.Age)<.15f || !cold.Inside(point) ) continue;
				_end[i]=age;
				_extinguished[i]=true;
				_quenched++;
			}
		}
	}

	private void Burn( Component.IDamageable target, Vector3 feet, float age, float damage = 55f )
	{
		if ( (feet - WorldPosition).LengthSquared > OuterRadius * OuterRadius ) return;
		for ( int i = 0; i < _count; ++i )
		{
			if ( age < _start[i] || age >= _end[i] ) continue;
			var delta = feet - _points[i];
			if ( delta.z < -14f || delta.z > 110f || delta.WithZ( 0f ).LengthSquared > _radius[i] * _radius[i] ) continue;
			if ( !_impact.Clear( _points[i] + Vector3.Up * 5f, feet + Vector3.Up * 14f, (target as Component)?.GameObject ) ) continue;
			var hit = new DamageInfo( damage, GameObject, GameObject ) { Origin = _points[i], Position = feet };
			hit.Tags.Add( "burn" );
			target.OnDamage( hit );
			return;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !_impact.IsValid() || _count == 0 ) return;
		var age = Time.Now - _impact.StartedAt;
		if ( age>=_nextChill && _quenched<_count ) { Quench(age); _nextChill=age+.095f; }
		Haze+=(Heat-Haze)*MathX.Clamp(Time.Delta*1.52f,0f,1f);
		if ( Networking.IsHost && age >= _nextDamage && age < Lifetime && _quenched<_count )
		{
			_nextDamage = age + .2f;
			foreach ( var player in Scene.GetAllComponents<Player>() )
				if ( player.IsValid() && player.Enabled && player.Health > 0f && !player.GetComponentInParent<BaseChair>().IsValid() ) Burn( player, player.WorldPosition, age );
			foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
				if ( npc.IsValid() && npc.Enabled && npc.Health > 0f && npc is Component.IDamageable target ) Burn( target, npc.WorldPosition, age );
			foreach ( var body in Scene.Get<SatelliteMapSystem>().Cache.Near( WorldPosition, OuterRadius + 512f ) )
			{
				if ( !body.IsValid() || !body.Active || body.IsProxy || (body.WorldPosition-WorldPosition).LengthSquared>(OuterRadius+512f)*(OuterRadius+512f) ) continue;
				if ( !SatelliteBombField.Vehicle(body) && !body.GetComponent<SatelliteGroundWeapon>().IsValid() ) continue;
				var receiver=body.GetComponent<Component.IDamageable>();
				if ( receiver is not null ) Burn( receiver, SatelliteBombField.Center(body), age, 23f );
			}
		}
	}
}
