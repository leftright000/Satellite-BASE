using Sandbox;

// Per-vehicle host state. The base never depends on any of the optional vehicle packs.
public sealed class SatelliteOpponent
{
	public Player Target { get; private set; }
	public Vector3 Point { get; private set; }
	public Vector3 Motion { get; private set; }
	public bool Visible { get; private set; }
	public bool Tracking { get; private set; }
	public bool Mounted { get; private set; }
	public bool Engaged => Visible && _reaction <= 0f && _safe <= 0f;
	private TimeUntil _reaction, _memory, _scan, _safe;
	private GameObject _hull;
	private bool _started;

	private static bool Alive( Player player ) => player.IsValid() && player.Active && player.Health > 0f && !player.IsSpawnProtected;

	private static GameObject Mount( Player player )
	{
		var seat = player.GetComponentInParent<BaseChair>( true );
		if ( !seat.IsValid() ) return null;
		var body = seat.GetComponentInParent<Rigidbody>( true );
		return body.IsValid() ? body.GameObject : seat.GameObject;
	}

	private static Vector3 Center( Player player, GameObject hull )
	{
		if ( !hull.IsValid() ) return player.WorldPosition + Vector3.Up * 36f;
		if ( hull.Tags.Has( "st_armor" ) ) return hull.WorldPosition + hull.WorldRotation.Up * 26f;
		return hull.WorldPosition + hull.WorldRotation.Up * 12f;
	}

	private static bool Clear( GameObject self, Vector3 eye, Vector3 point, Player player, GameObject hull )
	{
		foreach ( var field in self.Scene.GetAllComponents<SatelliteBombField>() )
			if ( field.Active && field.Masks( eye, point ) ) return false;
		var hit = self.Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( self )
			.WithoutTags( "trigger", "satellite_fx", "sky" ).Run();
		if ( hit.StartedSolid ) return false;
		if ( !hit.Hit ) return true;
		if ( !hit.GameObject.IsValid() ) return false;
		if ( hit.GameObject.GetComponentInParent<Player>( true ) == player ) return true;
		return hull.IsValid() && (hit.GameObject == hull || hit.GameObject.Root == hull);
	}

	public bool CanFire( GameObject self, Vector3 muzzle )
	{
		if ( !Engaged || !Alive( Target ) ) return false;
		var hull = Mount( Target );
		return hull == _hull && Clear( self, muzzle, Center( Target, hull ), Target, hull );
	}

	public void Observe( GameObject self, Vector3 eye, float radius )
	{
		if ( !_started )
		{
			_started = true;
			_safe = 4f;
			_scan = Game.Random.Float( 0f, .18f );
		}
		if ( _scan > 0f && (!Visible || Alive( Target )) ) return;
		_scan = Game.Random.Float( .12f, .2f );
		var best = radius * radius;
		Player next = null;
		GameObject vehicle = null;
		var position = Vector3.Zero;
		foreach ( var candidate in self.Scene.GetAllComponents<Player>() )
		{
			if ( !Alive( candidate ) ) continue;
			var hull = Mount( candidate );
			if ( hull.IsValid() && (hull == self || hull.Tags.Has( "st_opponent" )) ) continue;
			var p = Center( candidate, hull );
			var distance = (p - eye).LengthSquared;
			if ( distance > radius * radius ) continue;
			// A challenger has to be noticeably closer to cause a target switch.
			var score = distance * (candidate == Target ? .64f : 1f);
			if ( score >= best || !Clear( self, eye, p, candidate, hull ) ) continue;
			next = candidate;
			vehicle = hull;
			best = score;
			position = p;
		}
		Visible = next.IsValid();
		if ( !Visible )
		{
			Motion = Vector3.Zero;
			Tracking = _memory > 0f && Alive( Target );
			if ( !Tracking ) { Target = null; _hull = null; Mounted = false; }
			return;
		}
		if ( Target != next || _hull != vehicle || !Tracking )
		{
			// Only speed up identification after both the sight and lighting tests pass.
			bool lit=false;
			foreach ( var field in self.Scene.GetAllComponents<SatelliteBombField>() )
			{
				if ( !field.Active || !field.Illuminates(position) ) continue;
				lit=true;
				break;
			}
			_reaction = lit ? Game.Random.Float(.51f,.79f) : Game.Random.Float(.9f,1.45f);
		}
		else if ( _memory < 2.7f && _reaction <= 0f ) _reaction = .45f;
		_memory = 3.5f;
		Tracking = true;
		Target = next;
		_hull = vehicle;
		Mounted = vehicle.IsValid();
		Point = position;
		var body = Mounted ? vehicle.GetComponent<Rigidbody>() : null;
		Motion = body.IsValid() ? body.Velocity : next.Controller.IsValid() ? next.Controller.Velocity : Vector3.Zero;
	}
}
