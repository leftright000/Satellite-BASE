using Sandbox;

public sealed class SatelliteMunition : Component, Component.IPressable
{
	[Property] public int CallType { get; set; }
	private const int AtomicType = 5;
	private const int NapalmType = 6;
	private const float BombImpactSpeed = 450f;
	private bool IsRocket => CallType == (int)SatelliteCall.Rockets;
	[Sync( SyncFlags.FromHost )] public bool Launched { get; set; }
	[Sync( SyncFlags.FromHost )] public float LaunchedAt { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LaunchDirection { get; set; }
	private GameObject _stand;
	private GameObject _motor;
	private bool _spent;
	private Rigidbody _body;
	private BoxCollider _box;
	private Sandbox.ActionGraphs.CollisionActionComponent _contactObserver;
	private float _contactSpeed;
	private float _lastContactAt = -1f;

	protected override void OnStart()
	{
		ResolveParts();
		if ( Networking.IsHost && IsRocket && !Launched ) MountRocket();
		if ( Launched && _stand.IsValid() ) _stand.Enabled = false;
		BindContacts();
	}

	private void ResolveParts()
	{
		_body = GetComponent<Rigidbody>();
		_box = GetComponent<BoxCollider>();
		if ( IsRocket )
		{
			foreach ( var child in GameObject.Children )
				if ( child.Name == "Rocket cradle" ) _stand = child;
		}
	}

	// Only the physical Q-menu entity has this component. Support strikes
	// use ModelPath directly and never build a cradle.
	private void MountRocket()
	{
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 6f, WorldPosition + Vector3.Down * 48f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( ground.Hit && !ground.StartedSolid && ground.Normal.z > .7f )
		{
			var across = WorldRotation.Forward - ground.Normal * Vector3.Dot( WorldRotation.Forward, ground.Normal );
			if ( across.LengthSquared > .01f ) WorldRotation = Rotation.LookAt( across.Normal, ground.Normal );
			WorldPosition = ground.EndPosition + ground.Normal * 5.12f;
		}
	}

	// Until ignition both feet are compound shapes on the rocket's rigidbody.
	private void ReleaseCradle()
	{
		if ( !_stand.IsValid() ) return;
		using var scope = Scene.Push();
		var empty = new GameObject( false, "Empty rocket cradle" );
		empty.Flags |= GameObjectFlags.NotSaved;
		// The separate root no longer inherits the Q-menu entity's removal rights.
		empty.Tags.Add( "removable" );
		var ownership = GameObject.GetComponent<Ownable>();
		if ( ownership.IsValid() ) Ownable.Set( empty, ownership.Owner );
		empty.WorldPosition = _stand.WorldPosition;
		empty.WorldRotation = _stand.WorldRotation;
		empty.WorldScale = _stand.WorldScale;
		empty.AddComponent<ModelRenderer>().Model = _stand.GetComponent<ModelRenderer>().Model;
		foreach ( var shape in _stand.GetComponents<BoxCollider>() )
		{
			var copy = empty.AddComponent<BoxCollider>();
			copy.Center = shape.Center;
			copy.Scale = shape.Scale;
			copy.Static = false;
		}
		empty.AddComponent<Rigidbody>().EnableImpactDamage = false;
		_stand.Enabled = false;
		empty.Enabled = true;
		empty.NetworkSpawn( true, null );
	}

	public bool CanPress( Component.IPressable.Event e ) => IsRocket && !Launched && !_spent;

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e ) =>
		CanPress( e ) ? new Component.IPressable.Tooltip( "Launch rocket", "rocket_launch", null ) : null;

	public bool Press( Component.IPressable.Event e )
	{
		if ( !CanPress( e ) || !e.Source.IsValid() ) return false;
		Launch( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	private void Launch( GameObject source )
	{
		if ( !IsRocket || Launched || _spent || !Enabled || !source.IsValid() ) return;
		var player = source.GetComponentInParent<Player>( true );
		if ( !player.IsValid() || player.Network.Owner != Rpc.Caller || player.Health <= 0f ) return;
		if ( (player.WorldPosition - WorldPosition).Length > 160f ) return;
		// A use event can arrive before the first simulation frame.
		if ( !_body.IsValid() || !_stand.IsValid() ) ResolveParts();
		if ( !_body.IsValid() ) return;
		LaunchDirection = (WorldRotation.Forward + WorldRotation.Up * .24f).Normal;
		LaunchedAt = Time.Now;
		Launched = true;
		_body.Gravity = false;
		_body.MotionEnabled = false;
		ReleaseCradle();
		GameObject report;
		var nozzle = WorldPosition - WorldRotation.Forward * 21f;
		using ( Scene.Push() )
		{
			report = Sandbox.GameObject.Clone( "effects/satellite_strike_presentation.prefab", new Transform( nozzle ), null, false, "Rocket ignition" );
		}
		if ( !report.IsValid() ) return;
		report.Flags |= GameObjectFlags.NotSaved;
		var sound = report.GetComponent<SatelliteStrikePresentation>( true );
		if ( !sound.IsValid() ) { report.Destroy(); return; }
		sound.Effect = (int)SatelliteFx.RocketLaunch;
		sound.Duration = 1.8f;
		sound.StartedAt = LaunchedAt;
		report.Enabled = true;
		report.NetworkSpawn( true, null );
	}

	protected override void OnUpdate()
	{
		if ( !IsRocket || !Launched ) return;
		if ( _stand.IsValid() && _stand.Enabled ) _stand.Enabled = false;
		if ( _motor.IsValid() || Time.Now - LaunchedAt >= 2.2f ) return;
		// Isolate the trail renderer from the rocket so the strike presentation
		// cannot hide the physical model during its flight.
		_motor = new GameObject( GameObject, false, "Rocket exhaust" );
		_motor.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_motor.LocalPosition = Vector3.Forward;
		_motor.LocalRotation = Rotation.Identity;
		var fx = _motor.AddComponent<SatelliteStrikePresentation>();
		fx.Effect = (int)SatelliteFx.Rocket;
		fx.Duration = 2.2f;
		fx.StartedAt = LaunchedAt;
		fx.ImmediateFlightAudio = true;
		_motor.Enabled = true;
	}

	protected override void OnEnabled() => BindContacts();

	private void BindContacts()
	{
		if ( !Networking.IsHost || IsProxy || _contactObserver.IsValid() ) return;
		_contactObserver = GameObject.Components.Create<Sandbox.ActionGraphs.CollisionActionComponent>();
		// Breen cannot access Collision or its payload. The native adapter still
		// supplies the solid-contact event; its trigger events are separate.
		_contactObserver.CollisionStart = ignored => ContactAudio();
	}

	private void ContactAudio()
	{
		if ( !Networking.IsHost || IsProxy || !Enabled || _spent || _contactSpeed < 60f || Time.Now - _lastContactAt < .12f ) return;
		_lastContactAt = Time.Now;
		PlayContact( CallType, WorldPosition, Time.Now );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayContact( int type, Vector3 point, float startedAt )
	{
		if ( Time.Now - startedAt >= .2f ) return;
		var canister = (SatelliteCall)type == SatelliteCall.Cloud;
		var sound = SatelliteSpatialAudio.Play( canister ? "canister_bounce" : "airframe_collision_light", point );
		if ( sound is not null && !canister ) sound.Volume *= .24f;
	}

	private void StopContacts()
	{
		if ( !_contactObserver.IsValid() ) return;
		_contactObserver.CollisionStart = null;
		_contactObserver.Destroy();
		_contactObserver = null;
	}

	protected override void OnDisabled() => StopContacts();
	protected override void OnDestroy() => StopContacts();

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _spent || !_body.IsValid() ) return;
		var velocity = _body.Velocity;
		_contactSpeed = velocity.Length;
		var atomic = CallType == AtomicType;
		if ( IsRocket )
		{
			if ( !Launched ) return;
			var age = Time.Now - LaunchedAt;
			if ( age > 10f ) { GameObject.Destroy(); return; }
			// Give the exhaust time to light before the rocket clears the cradle.
			if ( age < .15f ) return;
			var direction = LaunchDirection;
			velocity = direction * MathX.Clamp( 220f + (age - .15f) * 2300f, 220f, 1750f );
			if ( age > .23f ) WorldRotation = Rotation.LookAt( direction );
		}
		else if ( _contactSpeed < (atomic ? BombImpactSpeed : 180f) ) return;
		var half = _box.IsValid() ? _box.Scale * 0.5f : new Vector3( 3,3,3 );
		var local = (WorldRotation.Inverse * velocity.Normal).Abs();
		var reach = Vector3.Dot( local, half );
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * Time.Delta + velocity.Normal * reach ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( !hit.Hit || hit.StartedSolid )
		{
			if ( IsRocket ) WorldPosition += velocity * Time.Delta;
			return;
		}
		// Sliding fast along a wall is not a heavy impact into that wall.
		if ( atomic && -Vector3.Dot( velocity, hit.Normal ) < BombImpactSpeed ) return;
		// Physical cards only. Aircraft deliveries retain the independent flyover scheduler.
		if ( atomic )
		{
			_spent = SatelliteAtomicBlast.Detonate( GameObject, hit.EndPosition + hit.Normal * 3f );
			return;
		}
		int variant = CallType == NapalmType ? (int)StBomb.Napalm :
			CallType == (int)SatelliteCall.Bombing ? (int)StBomb.Blast : CallType - 10;
		if ( variant >= 0 )
		{
			if ( -Vector3.Dot( velocity, hit.Normal ) < 180f ) return;
			_spent = SatelliteBombField.Release( GameObject, variant, hit.EndPosition, hit.Normal, velocity, hit.GameObject );
			return;
		}
		var system = Scene.Get<SatelliteStrikeSystem>();
		if ( system is null ) return;
		_spent = true;
		var call = (SatelliteCall)CallType;
		var round = new SatelliteRound { Call = call, Profile = SatelliteAttackProfile.For( call ), Visual = GameObject, Player = GameObject };
		system.FinishImpact( round, hit, hit.EndPosition + hit.Normal * 3f );
	}

	internal static string ModelPath( SatelliteCall call ) => call switch
	{
		SatelliteCall.Artillery => "models/satellite_support/ordnance/shell.vmdl",
		SatelliteCall.Bombing => "models/satellite_support/ordnance/bomb.vmdl",
		SatelliteCall.Cloud => "models/satellite_support/field/canister.vmdl",
		_ => "models/satellite_support/ordnance/rocket.vmdl"
	};
}

