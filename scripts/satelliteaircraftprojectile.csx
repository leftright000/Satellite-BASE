using Sandbox;

public sealed class SatelliteAircraftProjectile : Component
{
	private GameObject _aircraft;
	private GameObject _pilot;
	private SatelliteCall _call;
	private Vector3 _velocity;
	private Vector3 _origin;
	private TimeSince _age;
	private bool _ready;
	private int _mountKind, _signature;

	internal void Initialize( GameObject aircraft, GameObject pilot, SatelliteCall call, Vector3 velocity, int mountKind = -1 )
	{
		_aircraft = aircraft;
		_mountKind = mountKind;
		if ( mountKind >= 2 ) _signature = GetComponent<SatelliteStrikePresentation>().MountFx;
		_pilot = pilot;
		_call = call;
		_velocity = velocity;
		_origin = WorldPosition;
		WorldRotation = Rotation.LookAt( velocity.Normal );
		_age = 0f;
		_ready = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !_ready || !Networking.IsHost || IsProxy ) return;
		if ( _age > (_mountKind == 4 ? 8f : 12f) ) { GameObject.Destroy(); return; }
		var bomb = _call == SatelliteCall.Bombing;
		var end = WorldPosition + _velocity * Time.Delta;
		if ( bomb || _mountKind == 2 || _mountKind == 4 )
		{
			var gravity = Scene.PhysicsWorld.Gravity;
			end = DropAt( gravity, WorldPosition, _velocity, Time.Delta );
			_velocity += gravity * Time.Delta;
		}
		var hit = Scene.Trace.Ray( WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( _aircraft ).IgnoreGameObjectHierarchy( _pilot )
			.WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
		if ( hit.StartedSolid ) { GameObject.Destroy(); return; }
		if ( hit.Hit )
		{
			var profile = _mountKind == 4
				? new SatelliteAttackProfile { Radius = 144f, Damage = 104f, Force = .16f, ImpactSize = 94f }
				: _mountKind == 2
				? new SatelliteAttackProfile { Radius = 212f, Damage = 128f, Force = .38f, ImpactSize = 84f }
				: _mountKind == 3
					? new SatelliteAttackProfile { Radius = 314f, Damage = 245f, Force = .78f, ImpactSize = 132f }
					: new SatelliteAttackProfile { Radius = bomb ? 306f * SatelliteAttackProfile.BombScale : 176f, Damage = bomb ? 176f : 94f, Force = .45f, ImpactSize = bomb ? 103f * SatelliteAttackProfile.BombScale : 64f };
			// Only the traced collider qualifies for a direct hit. Nearby targets get splash.
			var directHull = _mountKind >= 2 ? SatelliteStrikeSystem.MountVehicleHit( hit.GameObject, hit.EndPosition, _origin, _pilot, GameObject, _mountKind ) : null;
			var round = new SatelliteRound { DirectHull = directHull, Call = _call, Profile = profile, Player = _pilot, Visual = GameObject, MountFx = _signature, VisualScale = _signature == 8 ? .5f : _signature == 7 ? .82f : _signature == 4 ? 1f : _signature == 5 ? .52f : .7f };
			var strikes = Scene.Get<SatelliteStrikeSystem>();
			if ( strikes is null ) GameObject.Destroy();
			else strikes.FinishImpact( round, hit, hit.EndPosition + hit.Normal * 4f );
			return;
		}
		WorldRotation = Rotation.LookAt( (end - WorldPosition).Normal );
		WorldPosition = end;
	}

	// Sandbox distances are inches. Compress the mortar range to the playable map.
	internal static float GroundSpeed( bool mortar, float elevation )
	{
		if ( !mortar ) return 690f / .0254f;
		var reach = MathX.Clamp( (68f - elevation) / 23f, 0f, 1f );
		return 1050f + 1650f * reach;
	}

	internal static Vector3 DropAt( Vector3 gravity, Vector3 origin, Vector3 velocity, float seconds ) =>
		origin + velocity * seconds + gravity * (.5f * seconds * seconds);
}
