using Sandbox;
using System.Collections.Generic;

internal sealed class StPartContact
{
	internal AircraftDamageSystem Target;
	internal Vector3 Point;
	internal int Hub, Control;
}

// One cache per live scene. No cross-map Component references.
public sealed class StSceneCache
{
	private Scene Scene;
	internal StSceneCache( Scene scene ) { Scene = scene; }
	internal readonly StRemoteInput Remote = new();

	// All bursts in the same tick share the list. Current transforms and occlusion
	// are still tested for every shot, up to the nearest solid hit.
	private readonly List<AircraftAnimationBridge> _rigs = new();
	private float _rigTime = -1f;
	internal StPartContact TraceParts( Vector3 from, Vector3 to, GameObject source, bool rotorsOnly )
	{
		float nearest = 2f;
		int hub = -1, control = -1;
		var line = to - from;
		float length2 = line.LengthSquared;
		if ( length2 < .0001f ) return null;
		if ( _rigTime != Time.Now )
		{
			_rigs.Clear();
			foreach ( var rig in Scene.GetAllComponents<AircraftAnimationBridge>() ) _rigs.Add( rig );
			_rigTime = Time.Now;
		}
		AircraftDamageSystem victim = null;
		foreach ( var rig in _rigs )
		{
			if ( !rig.IsValid() || !rig.Active || rig.GameObject == source ) continue;
			var craft = rig.Airframe;
			if ( !craft.IsValid() || !craft.Damage.IsValid() || craft.Damage.Destroyed ) continue;
			bool heli = craft.Configuration.Rotorcraft;
			bool bomber = craft.Kind == AircraftKind.Bomber;
			if ( rotorsOnly && !heli && !bomber ) continue;
			float radius = bomber ? 1200f : heli ? 690f : 600f;
			if ( rig.MainRadius > radius - 200f ) radius = rig.MainRadius + 200f;
			if ( craft.Damage.Arm * 2f > radius ) radius = craft.Damage.Arm * 2f;
			var offset = craft.WorldPosition - from;
			float t = MathX.Clamp( Vector3.Dot( offset, line ) / length2, 0f, 1f );
			if ( (offset - line * t).LengthSquared > radius * radius ) continue;
			if ( !heli && !rotorsOnly )
			{
				var result = rig.TraceControls( from, line );
				if ( result.x < nearest )
				{
					nearest = result.x; control = (int)result.y; hub = -1; victim = craft.Damage;
				}
			}
			if ( !heli && !bomber ) continue;
			for ( int i = heli ? 0 : 2; i < (heli ? 2 : 10); i++ )
			{
				float fraction = rig.TraceRotor( from, to, i );
				if ( fraction >= nearest ) continue;
				nearest = fraction; hub = i; control = -1; victim = craft.Damage;
			}
		}
		if ( !victim.IsValid() ) return null;
		return new StPartContact { Target = victim, Point = from + line * nearest, Hub = hub, Control = control };
	}

	private Player _player;
	private int _frame;
	private int _checked = -1;
	internal Player Local
	{
		get
		{
			if ( _player.IsValid() && _player.Active && _player.IsLocalPlayer ) return _player;
			if ( _checked == _frame ) return null;
			_checked = _frame;
			_player = null;
			foreach ( var candidate in Scene.GetAllComponents<Player>() )
				if ( candidate.IsLocalPlayer ) { _player = candidate; break; }
			return _player;
		}
	}

	// All fields can share a snapshot, but ownership, visibility, radius and
	// motion are evaluated per receiver on every application.
	private readonly List<Rigidbody> _bodies = new();
	private readonly List<Rigidbody> _near = new();
	private readonly List<List<Rigidbody>> _pool = new();
	private readonly Dictionary<int, int> _cells = new();
	private bool _indexed;
	private int Cell( float x ) => (int)MathX.Clamp( x / 2048f, -16000f, 16000f );
	private int Key( int x, int y ) => x * 32768 + y;
	private void ResetBodies()
	{
		_bodies.Clear();
		for ( int i = 0; i < _cells.Count; i++ ) _pool[i].Clear();
		_cells.Clear(); _near.Clear(); _indexed = false;
	}
	// The first field uses the linear snapshot. Only build a grid for multiple
	// concurrent queries on large scenes. Near is used only by the scheduled scan.
	// Nested release events always use the full immutable snapshot.
	private int _requests;
	internal List<Rigidbody> Near( Vector3 origin, float radius )
	{
		var all = Bodies;
		if ( ++_requests == 1 || all.Count < 160 || radius > 10000f ) return all;
		if ( !_indexed )
		{
			foreach ( var body in all )
			{
				if ( !body.IsValid() ) continue;
				var pos = body.WorldPosition;
				var key = Key( Cell( pos.x ), Cell( pos.y ) );
				if ( !_cells.TryGetValue( key, out var slot ) )
				{
					slot = _cells.Count;
					if ( slot >= _pool.Count ) _pool.Add( new List<Rigidbody>() );
					_cells[key] = slot;
				}
				_pool[slot].Add( body );
			}
			_indexed = true;
		}
		_near.Clear();
		int lastX = Cell( origin.x + radius ), lastY = Cell( origin.y + radius );
		for ( int x = Cell( origin.x - radius ); x <= lastX; x++ )
			for ( int y = Cell( origin.y - radius ); y <= lastY; y++ )
				if ( _cells.TryGetValue( Key( x, y ), out var index ) ) _near.AddRange( _pool[index] );
		return _near;
	}
	private float _snapshotTime = -1f;
	internal List<Rigidbody> Bodies
	{
		get
		{
			if ( _snapshotTime != Time.Now )
			{
				ResetBodies(); _requests = 0;
				foreach ( var body in Scene.GetAllComponents<Rigidbody>() ) _bodies.Add( body );
				_snapshotTime = Time.Now;
			}
			return _bodies;
		}
	}

	private float _slow, _fast;
	private int _bias;
	internal int Bias => _bias;
	internal void Frame()
	{
		_frame++;
		if ( _rigs.Count > 0 && _rigTime != Time.Now ) { _rigs.Clear(); _rigTime = -1f; }
		Remote.Collect();
		if ( _bodies.Count > 0 && _snapshotTime != Time.Now ) ResetBodies();
		if ( !SatelliteVfxSettings.Adaptive() ) { _slow = 0; _fast = 0; _bias = 0; return; }
		float dt = RealTime.Delta;
		if ( dt <= 0f || dt > .18f ) return;
		_slow = dt > .024f ? _slow + dt : MathX.Clamp( _slow - dt, 0f, 2f );
		_fast = dt < .018f ? _fast + dt : MathX.Clamp( _fast - dt * 2f, 0f, 6f );
		if ( _slow < 1.4f && _fast < 5f ) return;
		int next = (int)MathX.Clamp( _bias + (_slow >= 1.4f ? 1 : -1), 0, 2 );
		_fast = 0; _slow = 0;
		if ( next == _bias ) return;
		_bias = next;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}
}
