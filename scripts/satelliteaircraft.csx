using Sandbox;

public enum SatelliteAirframe { Scout, Twin, Stealth, Fleet, Thunder, Bomber, Ka50, Ka27M }
public enum SatelliteAirWeapon { MachineGun, Cannon, Rockets, Bombs }

[Title( "Satellite Aircraft" ), Icon( "flight" )]
public sealed class SatelliteAircraft : BaseChair
{
	[Sync( SyncFlags.FromHost )] public float JammedUntil { get; set; }
	[Property] public SatelliteAirframe Airframe { get; set; }
	[Property] public GameObject MainRotor { get; set; }
	[Property] public GameObject TailRotor { get; set; }
	[Property] public GameObject LowerRotor { get; set; }
	[Property] public GameObject CabinDoor { get; set; }
	[Property] public Vector3 CockpitOffset { get; set; }
	[Property] public Vector3 MuzzleOffset { get; set; }
	[Property] public float ChaseDistance { get; set; } = 290f;
	[Property] public float GearHeight { get; set; } = 25f;
	[Sync( SyncFlags.FromHost )] public bool EngineOn { get; set; }
	[Sync( SyncFlags.FromHost )] public bool HoverOn { get; set; }
	[Sync( SyncFlags.FromHost )] public float Spool { get; set; }
	[Sync( SyncFlags.FromHost )] public float Power { get; set; }
	[Sync( SyncFlags.FromHost )] public float Speed { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 FlightVelocity { get; set; }
	[Sync( SyncFlags.FromHost )] public int Selected { get; set; }
	[Sync( SyncFlags.FromHost )] public int Ammo { get; set; }
	[Sync( SyncFlags.FromHost )] public float BoardedAt { get; set; } = -100f;
	[Sync( SyncFlags.FromHost )] public int RejectionSequence { get; set; }

	private static SatelliteAirWeapon[] Loadout( SatelliteAirframe airframe ) => airframe switch
	{
		SatelliteAirframe.Scout => new SatelliteAirWeapon[] { SatelliteAirWeapon.MachineGun, SatelliteAirWeapon.Rockets },
		SatelliteAirframe.Twin => new SatelliteAirWeapon[] { SatelliteAirWeapon.MachineGun },
		SatelliteAirframe.Stealth => new SatelliteAirWeapon[] { SatelliteAirWeapon.Cannon, SatelliteAirWeapon.Rockets },
		SatelliteAirframe.Fleet => new SatelliteAirWeapon[] { SatelliteAirWeapon.Cannon, SatelliteAirWeapon.Rockets, SatelliteAirWeapon.Bombs },
		SatelliteAirframe.Thunder => new SatelliteAirWeapon[] { SatelliteAirWeapon.Cannon, SatelliteAirWeapon.Bombs },
		_ => new SatelliteAirWeapon[] { SatelliteAirWeapon.Bombs }
	};
	private readonly int[] _stores = new int[] { 360, 160, 12, 10 };
	private SatelliteAirWeapon[] _weapons;
	private Rigidbody _body;
	private GameObject _hudRoot;
	private SatelliteFlightHud _hud;
	private PlayerController _pilot;
	private PlayerController _localPilot;
	private BaseCombatWeapon _previousWeapon;
	private Vector3 _commands;
	private float _lift;
	private bool _fire;
	private bool _cockpit;
	private bool _grounded;
	private TimeSince _inputAge;
	private TimeUntil _sendIn;
	private TimeUntil _nextShot;
	private TimeUntil _nextToggle;
	private Rotation _mainRest;
	private Rotation _tailRest;
	private Rotation _lowerRest;
	private Rotation _doorRest;
	private SkinnedModelRenderer _boardingHands;
	private float _rotorAngle;
	private SoundHandle _engineAudio;
	private SoundHandle _engineStartupAudio;
	private SatelliteAirframe _audioAirframe;
	private float _audioRetryAt, _starterAge, _engineBed;
	private bool _audioObserved;
	private bool _audioEngineOn;
	private SoundHandle _loadAudio;
	private SoundHandle _windAudio;
	private SoundHandle _cabinAudio;
	private SoundHandle _doorAudio;
	private SoundHandle _touchdownAudio;
	private SoundHandle _uiAudio;
	private SoundHandle _wheelRollAudio;
	private SoundHandle _wheelBrakeAudio;
	private float[] _flightRetryAt = new float[4];
	private float _wheelAudioSpeed;
	private float _wheelAudioAt;
	private float _wheelBrakeQuiet;
	private bool _wheelBraking;
	private TimeUntil _wheelBrakeIn;
	private float _doorAudioProgress;
	private int _doorAudioDirection;
	private bool _doorAudioObserved;
	private bool _flightAudioObserved;
	private bool _flightAudioGrounded;
	private float _flightAudioAirborneAt;
	private float _flightAudioDescent;
	private TimeUntil _flightGroundIn;
	private TimeUntil _touchdownIn;
	private bool _localAudioObserved;
	private bool _audioTriggerHeld;
	private bool _audioHostTriggerHeld;
	private bool _audioFreshFire;
	private bool _audioPendingTrigger;
	private float _audioRejectUntil;
	private int _audioRejection;
	private int _audioSelected;
	private bool _audioHover;
	private TimeUntil _uiIn;

	internal bool IsRotorcraft => Airframe is SatelliteAirframe.Scout or SatelliteAirframe.Twin or SatelliteAirframe.Ka50 or SatelliteAirframe.Ka27M;
	internal bool HasWeapons => Airframe is not (SatelliteAirframe.Ka50 or SatelliteAirframe.Ka27M);
	private SatelliteAirWeapon[] Weapons => _weapons ??= Loadout( Airframe );
	private int WeaponCount => Airframe == SatelliteAirframe.Fleet ? 3 : Airframe is SatelliteAirframe.Twin or SatelliteAirframe.Bomber ? 1 : 2;
	internal SatelliteAirWeapon Weapon => Weapons[Selected % WeaponCount];
	internal float Altitude
	{
		get
		{
			var hit = Ground( 32000f );
			return hit.Hit && !hit.StartedSolid ? MathX.Clamp( WorldPosition.z - hit.EndPosition.z - GearHeight, 0f, 32000f ) * .0254f : -1f;
		}
	}
	private Player PlayerInSeat => GetOccupant()?.GetComponent<Player>();

	protected override void OnStart()
	{
		base.OnStart();
		_body = GetComponent<Rigidbody>();
		if ( MainRotor.IsValid() ) _mainRest = MainRotor.LocalRotation;
		if ( TailRotor.IsValid() ) _tailRest = TailRotor.LocalRotation;
		if ( LowerRotor.IsValid() ) _lowerRest = LowerRotor.LocalRotation;
		if ( CabinDoor.IsValid() ) _doorRest = CabinDoor.LocalRotation;
		if ( Networking.IsHost && HasWeapons ) Ammo = _stores[(int)Weapon];
	}

	public override bool CanEnter( PlayerController player ) => base.CanEnter( player ) &&
		player.IsValid() && (player.WorldPosition - WorldPosition).Length < ChaseDistance + 65f &&
		(!_body.IsValid() || _body.Velocity.Length < 135f);

	public override bool CanLeave( PlayerController player )
	{
		if ( !base.CanLeave( player ) || BoardAge() < 1.94f || (_body.IsValid() && _body.Velocity.Length >= 135f) ) return false;
		var floor = Ground( GearHeight + 12f );
		return floor.Hit && !floor.StartedSolid && floor.Normal.z > .5f;
	}

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) { StopLocalFeedback(); StopEngineAudio(); return; }
		var player = PlayerInSeat;
		var local = player.IsValid() && player.IsLocalPlayer && player.Health > 0f ? player.Controller : null;
		if ( local != _localPilot ) ChangeLocalPilot( local );
		if ( local.IsValid() )
		{
			ReadLocalControls();
			_hud?.UpdateAircraft( this );
			UpdateSight();
		}
		AnimateEngine();
		if ( CabinDoor.IsValid() )
		{
			var age = BoardAge();
			var door = SatelliteCabinBoarding.Door( age );
			CabinDoor.LocalRotation = _doorRest * Rotation.FromYaw( -76f * door );
			ObserveDoorAudio( door );
			if ( age >= 1.12f ) ReleaseDoorFrame();
		}
	}

	private void ChangeLocalPilot( PlayerController local )
	{
		StopLocalFeedback();
		if ( _localPilot.IsValid() && _previousWeapon.IsValid() )
			_localPilot.GetComponent<PlayerInventory>()?.SwitchWeapon( _previousWeapon, false );
		_previousWeapon = null;
		_hudRoot?.Destroy();
		_hudRoot = null;
		_hud = null;
		_localPilot = local;
		_cockpit = false;
		_sendIn = 0f;
		if ( !local.IsValid() ) return;
		var inventory = local.GetComponent<PlayerInventory>();
		if ( inventory.IsValid() )
		{
			_previousWeapon = inventory.ActiveWeapon;
			inventory.SwitchWeapon( null, false );
		}
		_hudRoot = new GameObject( GameObject, true, "Local flight HUD" );
		_hudRoot.Flags |= GameObjectFlags.NotSaved;
		_hudRoot.NetworkMode = NetworkMode.Never;
		var screen = _hudRoot.Components.Create<ScreenPanel>();
		screen.ZIndex = 20;
		_hud = screen.GetPanel()?.AddChild<SatelliteFlightHud>();
	}

	private void ReadLocalControls()
	{
		var inventory = _localPilot.GetComponent<PlayerInventory>();
		if ( inventory.IsValid() && inventory.ActiveWeapon.IsValid() ) inventory.SwitchWeapon( null, false );
		var inputAllowed = !Mouse.Visible && !Input.Suppressed && BoardAge() >= 1.94f;
		ObserveLocalAudio( SatelliteFlightControls.Down( 11 ), inputAllowed );
		if ( !inputAllowed )
		{
			if ( (float)_sendIn <= 0f ) SendControls( Vector3.Zero, 0f, false );
			return;
		}
		if ( SatelliteFlightControls.Pressed( 12 ) )
		{
			_cockpit = !_cockpit;
			LocalFeedback( "ui_mode" );
		}
		var actions = (SatelliteFlightControls.Pressed( 0 ) ? 1 : 0) | (SatelliteFlightControls.Pressed( 9 ) ? 2 : 0) |
			(SatelliteFlightControls.Pressed( 10 ) ? 4 : 0) | (SatelliteFlightControls.Pressed( 13 ) ? 8 : 0);
		if ( actions != 0 ) SeatActions( actions );
		if ( (float)_sendIn > 0f ) return;
		float Axis( int negative, int positive ) => (SatelliteFlightControls.Down( positive ) ? 1f : 0f) - (SatelliteFlightControls.Down( negative ) ? 1f : 0f);
		var climb = Axis( 2, 1 );
		var level = SatelliteFlightControls.Down( 7 );
		var pitch = 0f;
		if ( !IsRotorcraft && (level || climb != 0f) )
		{
			var targetPitch = level ? 0f : -climb * 8f;
			pitch = MathX.Clamp( (targetPitch - WorldRotation.Angles().pitch) * .08f, -1f, 1f );
		}
		var power = SatelliteFlightControls.Down( 8 ) ? -1f : climb;
		SendControls( new Vector3( pitch, level ? 0f : Axis( 3, 4 ), Axis( 5, 6 ) ), power, SatelliteFlightControls.Down( 11 ) );
	}

	private void SendControls( Vector3 axes, float lift, bool fire )
	{
		_sendIn = .045f;
		PilotInput( axes, lift, fire );
	}

	private bool AuthenticatedPilot()
	{
		var pilot = PlayerInSeat;
		return pilot.IsValid() && pilot.Health > 0f && Rpc.Caller is not null && pilot.Network.Owner == Rpc.Caller;
	}

	[Rpc.Host( NetFlags.Unreliable )]
	private void PilotInput( Vector3 axes, float lift, bool fire )
	{
		if ( !AuthenticatedPilot() ) return;
		_commands = new Vector3( ClampAxis( axes.x ), ClampAxis( axes.y ), ClampAxis( axes.z ) );
		_lift = ClampAxis( lift );
		_fire = fire;
		_inputAge = 0f;
	}

	private static float ClampAxis( float value ) => float.IsFinite( value ) ? MathX.Clamp( value, -1f, 1f ) : 0f;

	[Rpc.Host]
	private void SeatActions( int actions )
	{
		if ( !AuthenticatedPilot() || BoardAge() < 1.94f || (float)_nextToggle > 0f ) return;
		_nextToggle = .14f;
		if ( (actions & 8) != 0 ) { AskToLeave( GetOccupant() ); return; }
		if ( (actions & 1) != 0 )
		{
			EngineOn = !EngineOn;
			if ( !EngineOn ) HoverOn = false;
		}
		if ( (actions & 2) != 0 && IsRotorcraft && EngineOn ) HoverOn = !HoverOn;
		if ( (actions & 4) != 0 && HasWeapons )
		{
			Selected = (Selected + 1) % WeaponCount;
			Ammo = _stores[(int)Weapon];
		}
	}

	private SceneTraceResult Ground( float distance ) => Scene.Trace.Ray( WorldPosition, WorldPosition - Vector3.Up * distance )
		.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger", "satellite_fx", "sky" ).Run();

	protected override void OnFixedUpdate()
	{
		if ( !Game.IsPlaying || !Networking.IsHost || IsProxy || !_body.IsValid() ) return;
		var pilot = GetOccupant();
		if ( pilot != _pilot )
		{
			_pilot = pilot;
			_inputAge = 1f;
			if ( CabinDoor.IsValid() ) BoardedAt = pilot.IsValid() ? Time.Now : -100f;
		}
		if ( !_pilot.IsValid() || !PlayerInSeat.IsValid() || PlayerInSeat.Health <= 0f )
		{
			EngineOn = false;
			HoverOn = false;
			_inputAge = 1f;
		}
		if ( _inputAge > .28f ) { _commands = Vector3.Zero; _lift = 0f; _fire = false; }
		var floor = Ground( GearHeight + 9f );
		_grounded = floor.Hit && !floor.StartedSolid && floor.Normal.z > .5f;
		var dt = Time.Delta;
		Spool = Approach( Spool, EngineOn ? 1f : 0f, dt * (EngineOn ? .65f : .83f) );
		var velocity = _body.Velocity;
		if ( _grounded && !IsRotorcraft && EngineOn && Power > .03f )
		{
			// Rolling gear: compensate for the low-speed contact drag without overriding impacts.
			var nominal = FlightVelocity.WithZ( 0f );
			var actual = velocity.WithZ( 0f );
			if ( (nominal - actual).LengthSquared < 175f * 175f ) velocity = Vector3.Lerp( actual, nominal, .92f ).WithZ( velocity.z );
		}
		var angles = WorldRotation.Angles();
		if ( IsRotorcraft ) FlyRotorcraft( ref velocity, ref angles, dt );
		else FlyFixedWing( ref velocity, ref angles, dt );
		if ( _grounded && velocity.z < 0f )
		{
			var clearance = WorldPosition.z - floor.EndPosition.z - GearHeight;
			velocity = velocity.WithZ( clearance <= 1f ? 0f : -MathX.Clamp( clearance * 7f, 4f, 36f ) );
		}
		if ( _grounded && velocity.LengthSquared < 450f && Spool <= .01f ) velocity = Vector3.Zero;
		WorldRotation = angles.ToRotation();
		_body.AngularVelocity = Vector3.Zero;
		_body.Velocity = velocity;
		Speed = velocity.Length;
		FlightVelocity = velocity;
		_audioFreshFire = _fire && !_audioHostTriggerHeld;
		_audioHostTriggerHeld = _fire;
		if ( Time.Now >= JammedUntil && HasWeapons && _fire && EngineOn && Spool > .7f && Ammo > 0 && (float)_nextShot <= 0f ) Fire();
		else if ( _audioFreshFire ) RejectionSequence++;
	}

	private void FlyRotorcraft( ref Vector3 velocity, ref Angles angles, float dt )
	{
		var light = Airframe is SatelliteAirframe.Scout or SatelliteAirframe.Ka50;
		var response = light ? 3.4f : 2.1f;
		var authority = MathX.Clamp( (Spool - .2f) * 1.3f, 0f, 1f );
		var pitch = _commands.x;
		var roll = _commands.y;
		angles.yaw -= _commands.z * (light ? 98f : 68f) * authority * dt;
		var heading = Rotation.FromYaw( angles.yaw );
		var canTilt = !_grounded || _lift > 0f;
		angles.pitch = Blend( angles.pitch, canTilt ? pitch * 20f * authority : 0f, dt * response );
		angles.roll = Blend( angles.roll, canTilt ? roll * 24f * authority : 0f, dt * response );
		Power = Spool * (.55f + .4f * _lift);
		var target = (heading.Forward * pitch + heading.Right * roll * .68f) * (light ? 860f : 610f) * authority;
		var damping = HoverOn ? response : _grounded ? 5f : .42f;
		var accelerating = target.LengthSquared > 1f;
		var horizontal = Vector3.Lerp( velocity.WithZ( 0f ), canTilt ? target : Vector3.Zero, MathX.Clamp( dt * (accelerating ? response * .57f : damping), 0f, 1f ) );
		var vertical = velocity.z - 420f * dt;
		if ( Spool > .62f )
		{
			var rate = light ? 320f : 225f;
			vertical = Blend( velocity.z, _lift * rate, dt * (HoverOn ? 4.7f : 1.9f) );
		}
		velocity = horizontal.WithZ( vertical );
	}

	private void FlyFixedWing( ref Vector3 velocity, ref Angles angles, float dt )
	{
		var heavy = Airframe == SatelliteAirframe.Bomber;
		var maximum = Airframe switch { SatelliteAirframe.Stealth => 2440f, SatelliteAirframe.Fleet => 2100f, SatelliteAirframe.Thunder => 1390f, _ => 1580f };
		var stall = heavy ? 650f : Airframe == SatelliteAirframe.Thunder ? 365f : 495f;
		var agility = heavy ? .57f : Airframe == SatelliteAirframe.Stealth ? 1.16f : 1f;
		Power = EngineOn ? MathX.Clamp( Power + _lift * dt * .43f, 0f, 1f ) : Approach( Power, 0f, dt );
		var forwardSpeed = MathX.Clamp( Vector3.Dot( velocity, Rotation.FromYaw( angles.yaw ).Forward ), 0f, 6000f );
		var authority = MathX.Clamp( forwardSpeed / stall, .18f, 1f );
		angles.yaw -= (_commands.z * (_grounded ? 48f : 29f) + (_grounded ? 0f : angles.roll * .70f)) * agility * authority * dt;
		angles.pitch = MathX.Clamp( angles.pitch + _commands.x * 58f * agility * authority * dt, -54f, 54f );
		if ( _grounded )
		{
			angles.roll = Blend( angles.roll, 0f, dt * 7f );
			angles.pitch = forwardSpeed < stall * .88f ? Blend( angles.pitch, 0f, dt * 8f ) : MathX.Clamp( angles.pitch, -16f, 3f );
		}
		else angles.roll = Blend( angles.roll, _commands.y * 67f * authority, dt * 2.5f * agility );
		var desired = Power * Spool * maximum;
		var acceleration = (heavy ? 410f : 570f) * (desired > forwardSpeed ? Spool : _grounded ? 1.3f : .42f);
		if ( _grounded && _lift < 0f ) acceleration *= 2.25f;
		var speed = Approach( forwardSpeed, desired, acceleration * dt );
		var nose = angles.ToRotation().Forward;
		var rotating = _grounded && speed >= stall && nose.z > .055f;
		var airborne = !_grounded || rotating;
		var sink = MathX.Clamp( 1f - speed / stall, 0f, 1f ) * 235f;
		var vertical = airborne ? Blend( velocity.z, nose.z * speed - sink, dt * 2.7f ) : -18f;
		if ( rotating && vertical < 95f ) vertical = 95f;
		var heading = nose.WithZ( 0f ).Normal;
		var lateral = velocity.WithZ( 0f ) - heading * Vector3.Dot( velocity, heading );
		velocity = (heading * speed + lateral * MathX.Clamp( 1f - dt * 7f, 0f, 1f )).WithZ( vertical );
	}

	private static float Blend( float from, float to, float weight ) => from + (to - from) * MathX.Clamp( weight, 0f, 1f );
	private static float Approach( float from, float to, float step ) => from + MathX.Clamp( to - from, -step, step );

	private void Fire()
	{
		var player = PlayerInSeat;
		var system = Scene.Get<SatelliteStrikeSystem>();
		if ( !player.IsValid() || system is null || !system.AircraftFire( (int)Weapon, WorldPosition + WorldRotation * MuzzleOffset,
			WorldRotation.Forward, _body.Velocity, GameObject, player.GameObject ) )
		{
			if ( _audioFreshFire ) RejectionSequence++;
			return;
		}
		Ammo = --_stores[(int)Weapon];
		_nextShot = Weapon switch { SatelliteAirWeapon.MachineGun => .11f, SatelliteAirWeapon.Cannon => .21f, SatelliteAirWeapon.Rockets => .49f, _ => .85f };
	}

	private void AnimateEngine()
	{
		_rotorAngle = (_rotorAngle + Time.Delta * Spool * 1520f) % 360f;
		if ( MainRotor.IsValid() ) MainRotor.LocalRotation = _mainRest * Rotation.FromYaw( _rotorAngle );
		if ( TailRotor.IsValid() ) TailRotor.LocalRotation = _tailRest * Rotation.FromAxis( Vector3.Left, _rotorAngle * 2.44f );
		if ( LowerRotor.IsValid() ) LowerRotor.LocalRotation = _lowerRest * Rotation.FromYaw( -_rotorAngle );
		var camera = Scene.Camera;
		if ( !camera.IsValid() || (camera.WorldPosition - WorldPosition).LengthSquared >= 10000f * 10000f )
		{
			StopEngineAudio();
			return;
		}
		if ( _audioAirframe != Airframe )
		{
			StopEngineAudio();
			_audioAirframe = Airframe;
			_audioObserved = false;
		}
		var name = EngineVoice( Airframe );
		var startupName = StartupVoice( Airframe );
		var shutdownName = ShutdownVoice( Airframe );
		if ( !_audioObserved )
		{
			_audioObserved = true;
			_audioEngineOn = EngineOn;
		}
		else if ( EngineOn != _audioEngineOn )
		{
			_audioEngineOn = EngineOn;
			_engineStartupAudio?.Stop( .08f );
			_starterAge = 0f;
			_engineStartupAudio = SatelliteSpatialAudio.Play( EngineOn ? startupName : shutdownName, WorldPosition, .05f );
		}
		var transitionName = EngineOn ? startupName : shutdownName;
		if ( _engineStartupAudio is not null && _engineStartupAudio.IsPlaying )
		{
			_engineStartupAudio.Position = WorldPosition;
			_engineStartupAudio.Volume = .3f * SatelliteSpatialAudio.Gain( transitionName );
			_engineStartupAudio.Pitch = SatelliteSpatialAudio.Pitch( transitionName );
		}
		var target = Spool;
		if ( EngineOn && _engineStartupAudio is not null && _engineStartupAudio.IsPlaying )
		{
			_starterAge += Time.Delta * _engineStartupAudio.Pitch;
			var phase = SatelliteSpatialAudio.StartupBlend( startupName, _starterAge );
			_engineStartupAudio.Volume *= 1f - .94f * phase * phase;
			target *= .19f + phase * .81f;
		}
		_engineBed += (target - _engineBed) * MathX.Clamp( Time.Delta * 4f, 0f, 1f );
		AnimateFlightAudio( _engineBed );
		if ( _engineBed <= .012f )
		{
			_audioRetryAt = 0f;
			_engineAudio?.Stop( .08f );
			_engineAudio = null;
			return;
		}
		if ( _engineAudio is null || !_engineAudio.IsPlaying )
		{
			if ( Time.Now < _audioRetryAt ) return;
			_audioRetryAt = Time.Now + 2f;
			_engineAudio = SatelliteSpatialAudio.Play( name, WorldPosition );
		}
		if ( _engineAudio is null ) return;
		_engineAudio.Position = WorldPosition;
		_engineAudio.Volume = _engineBed * (IsRotorcraft ? .45f : .31f) * SatelliteSpatialAudio.Gain( name );
		_engineAudio.Pitch = (.72f + (IsRotorcraft ? Spool : Power) * .40f) * SatelliteSpatialAudio.Pitch( name );
	}

	private void LocalFeedback( string name )
	{
		var pilot = PlayerInSeat;
		if ( !_localPilot.IsValid() || !pilot.IsValid() || !pilot.IsLocalPlayer || pilot.Health <= 0f || (float)_uiIn > 0f ) return;
		_uiIn = .12f;
		_uiAudio?.Stop( .04f );
		_uiAudio = SatelliteSpatialAudio.PlayLocal( name, .2f );
	}

	private void ObserveLocalAudio( bool trigger, bool inputAllowed )
	{
		if ( _localAudioObserved && inputAllowed )
		{
			if ( Selected != _audioSelected || HoverOn != _audioHover ) LocalFeedback( "ui_mode" );
			if ( trigger && !_audioTriggerHeld )
			{
				_audioPendingTrigger = true;
				_audioRejectUntil = Time.Now + 1f;
			}
			// Only the host reports actual gate/clearance failures. Old or suppressed input is consumed.
			if ( RejectionSequence != _audioRejection && _audioPendingTrigger && Time.Now <= _audioRejectUntil )
			{
				LocalFeedback( "ui_error" );
				_audioPendingTrigger = false;
			}
		}
		else _audioPendingTrigger = false;
		_audioSelected = Selected;
		_audioHover = HoverOn;
		_audioRejection = RejectionSequence;
		_audioTriggerHeld = trigger;
		_localAudioObserved = true;
	}

	private void StopLocalFeedback()
	{
		_uiAudio?.Stop( .04f ); _uiAudio = null;
		_uiIn = 0f;
		_localAudioObserved = false;
		_audioTriggerHeld = false;
		_audioPendingTrigger = false;
	}

	private void ObserveDoorAudio( float door )
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() || (camera.WorldPosition - WorldPosition).LengthSquared >= 10000f * 10000f ) return;
		if ( _doorAudioObserved )
		{
			var direction = door - _doorAudioProgress > .0001f ? 1 : _doorAudioProgress - door > .0001f ? -1 : 0;
			if ( direction != 0 && direction != _doorAudioDirection )
			{
				_doorAudio?.Stop( .05f );
				_doorAudio = SatelliteSpatialAudio.Play( direction > 0 ? "airframes/door_open" : "airframes/door_close", WorldPosition );
				if ( _doorAudio is not null ) _doorAudio.Volume = .2f * SatelliteSpatialAudio.Gain( direction > 0 ? "airframes/door_open" : "airframes/door_close" );
			}
			if ( direction != 0 || door == 0f || door == 1f ) _doorAudioDirection = direction;
		}
		_doorAudioProgress = door;
		_doorAudioObserved = true;
		if ( _doorAudio is not null && _doorAudio.IsPlaying ) _doorAudio.Position = WorldPosition;
	}

	private SoundHandle FlightLayer( SoundHandle handle, int slot, string name, Vector3 position, float volume, float pitch, bool local = false )
	{
		if ( volume < .006f ) { handle?.Stop( .15f ); _flightRetryAt[slot] = 0f; return null; }
		if ( handle is null || !handle.IsPlaying )
		{
			if ( Time.Now < _flightRetryAt[slot] ) return handle;
			_flightRetryAt[slot] = Time.Now + 2f;
			handle = local ? SatelliteSpatialAudio.PlayLocal( name ) : SatelliteSpatialAudio.Play( name, position, .12f, .4f );
		}
		if ( handle is not null )
		{
			handle.Position = position;
			handle.Volume = volume * SatelliteSpatialAudio.Gain( name );
			handle.Pitch = pitch * SatelliteSpatialAudio.Pitch( name );
		}
		return handle;
	}

	private void AnimateFlightAudio( float powered )
	{
		var pilot = PlayerInSeat;
		var cockpit = _cockpit && _localPilot.IsValid() && pilot.IsValid() && pilot.IsLocalPlayer && pilot.Health > 0f;
		var pitch = .72f + (IsRotorcraft ? Spool : Power) * .4f;
		_loadAudio = FlightLayer( _loadAudio, 0, IsRotorcraft ? "airframes/blade_load" : "airframes/jet_load", WorldPosition,
			powered * Power * Power * .16f, pitch );
		var speed = MathX.Clamp( Speed / 2400f, 0f, 1.35f );
		_windAudio = FlightLayer( _windAudio, 1, "airframes/airflow", WorldPosition,
			speed * speed * (cockpit ? .045f : .14f), .68f + speed * .45f );
		_cabinAudio = FlightLayer( _cabinAudio, 2, IsRotorcraft ? "airframes/rotor_cabin" : "airframes/jet_cabin", Scene.Camera.WorldPosition,
			cockpit ? powered * .12f : 0f, pitch, true );
		var groundSpeed = new Vector3( FlightVelocity.x, FlightVelocity.y, 0f ).Length;
		if ( (float)_flightGroundIn <= 0f )
		{
			_flightGroundIn = .1f;
			// Reuse the actual legacy ground query; no new synchronized gameplay state is needed.
			var floor = Ground( GearHeight + 9f );
			var grounded = floor.Hit && !floor.StartedSolid && floor.Normal.z > .5f;
			// The legacy fixed-wing flight model has rolling gear. Rotor skids never use wheel cues.
			var elapsed = Time.Now - _wheelAudioAt;
			var loss = _wheelAudioSpeed - groundSpeed;
			var slowing = _flightAudioObserved && grounded && _flightAudioGrounded && !IsRotorcraft &&
				groundSpeed >= 100f && loss >= 20f && elapsed > 0f && loss / elapsed >= 250f;
			if ( slowing )
			{
				_wheelBrakeQuiet = 0f;
				if ( !_wheelBraking && (float)_wheelBrakeIn <= 0f )
				{
					_wheelBrakeIn = 1.5f;
					_wheelBrakeAudio?.Stop( .05f );
					_wheelBrakeAudio = SatelliteSpatialAudio.Play( "wheel_brake", WorldPosition );
					if ( _wheelBrakeAudio is not null ) _wheelBrakeAudio.Volume = .15f * SatelliteSpatialAudio.Gain( "wheel_brake" );
				}
				_wheelBraking = true;
			}
			else
			{
				_wheelBrakeQuiet += elapsed;
				if ( !grounded || groundSpeed <= 25f || _wheelBrakeQuiet > .6f ) _wheelBraking = false;
			}
			_wheelAudioSpeed = groundSpeed;
			_wheelAudioAt = Time.Now;
			if ( !_flightAudioObserved || (!grounded && _flightAudioGrounded) ) _flightAudioAirborneAt = Time.Now;
			if ( _flightAudioObserved && grounded && !_flightAudioGrounded && Time.Now - _flightAudioAirborneAt > .3f &&
				(_flightAudioDescent < -30f || new Vector3( FlightVelocity.x, FlightVelocity.y, 0f ).LengthSquared > 60f * 60f) && (float)_touchdownIn <= 0f )
			{
				_touchdownIn = .75f;
				_touchdownAudio?.Stop( .05f );
				_touchdownAudio = SatelliteSpatialAudio.Play( "airframes/touchdown", WorldPosition );
				if ( _touchdownAudio is not null ) _touchdownAudio.Volume = .2f * SatelliteSpatialAudio.Gain( "airframes/touchdown" );
			}
			if ( !grounded ) _flightAudioDescent = FlightVelocity.z;
			_flightAudioGrounded = grounded;
			_flightAudioObserved = true;
		}
		var rolling = _flightAudioGrounded && !IsRotorcraft && groundSpeed > 25f;
		_wheelRollAudio = FlightLayer( _wheelRollAudio, 3, "wheel_roll", WorldPosition,
			rolling ? MathX.Clamp( (groundSpeed - 25f) / 900f, 0f, .14f ) : 0f, .8f + MathX.Clamp( groundSpeed / 1600f, 0f, .5f ) );
		if ( !rolling ) { _wheelBrakeAudio?.Stop( .1f ); _wheelBrakeAudio = null; }
		if ( _wheelBrakeAudio is not null && _wheelBrakeAudio.IsPlaying ) _wheelBrakeAudio.Position = WorldPosition;
		if ( _touchdownAudio is not null && _touchdownAudio.IsPlaying ) _touchdownAudio.Position = WorldPosition;
	}

	private static string EngineVoice( SatelliteAirframe airframe ) => airframe switch
	{
		SatelliteAirframe.Scout or SatelliteAirframe.Ka50 => "airframes/scout_rotor",
		SatelliteAirframe.Twin or SatelliteAirframe.Ka27M => "airframes/utility_rotor",
		SatelliteAirframe.Stealth => "airframes/interceptor",
		SatelliteAirframe.Fleet => "airframes/multirole",
		SatelliteAirframe.Thunder => "airframes/heavy_fighter",
		_ => "airframes/four_engine"
	};

	private static string StartupVoice( SatelliteAirframe airframe ) => airframe switch
	{
		SatelliteAirframe.Ka50 => "airframes/ka50_start",
		SatelliteAirframe.Ka27M => "airframes/ka27m_start",
		SatelliteAirframe.Scout => "airframes/ka50_start",
		SatelliteAirframe.Twin => "airframes/ka27m_start",
		SatelliteAirframe.Stealth => "airframes/f22_start",
		SatelliteAirframe.Fleet => "airframes/rafale_start",
		SatelliteAirframe.Thunder => "airframes/su35_start",
		_ => "airframes/tu160_start"
	};

	private static string ShutdownVoice( SatelliteAirframe airframe ) => airframe switch
	{
		SatelliteAirframe.Ka50 => "airframes/ka50_stop",
		SatelliteAirframe.Ka27M => "airframes/ka27m_stop",
		SatelliteAirframe.Scout => "airframes/ka50_stop",
		SatelliteAirframe.Twin => "airframes/ka27m_stop",
		SatelliteAirframe.Stealth => "airframes/f22_stop",
		SatelliteAirframe.Fleet => "airframes/rafale_stop",
		SatelliteAirframe.Thunder => "airframes/su35_stop",
		_ => "airframes/tu160_stop"
	};

	private void StopEngineAudio()
	{
		_engineBed = 0f;
		_engineAudio?.Stop();
		_engineAudio = null;
		_engineStartupAudio?.Stop();
		_engineStartupAudio = null;
		_loadAudio?.Stop( .15f ); _loadAudio = null;
		_windAudio?.Stop( .15f ); _windAudio = null;
		_cabinAudio?.Stop( .15f ); _cabinAudio = null;
		_doorAudio?.Stop( .1f ); _doorAudio = null;
		_touchdownAudio?.Stop( .1f ); _touchdownAudio = null;
		_uiAudio?.Stop( .04f ); _uiAudio = null;
		_wheelRollAudio?.Stop( .15f ); _wheelRollAudio = null;
		_wheelBrakeAudio?.Stop( .1f ); _wheelBrakeAudio = null;
		_wheelAudioSpeed = 0f;
		_wheelAudioAt = 0f;
		_wheelBrakeQuiet = 0f;
		_wheelBraking = false;
		_wheelBrakeIn = 0f;
		_doorAudioObserved = false;
		_doorAudioDirection = 0;
		_flightAudioObserved = false;
		_flightGroundIn = 0f;
		_touchdownIn = 0f;
		for ( var i = 0; i < _flightRetryAt.Length; i++ ) _flightRetryAt[i] = 0f;
		_audioRetryAt = 0f;
		_audioObserved = false;
	}

	private float BoardAge() => CabinDoor.IsValid() && BoardedAt != -100f ? MathX.Clamp( Time.Now - BoardedAt, 0f, 3f ) : 3f;

	public override void UpdatePlayerAnimator( PlayerController controller, SkinnedModelRenderer renderer )
	{
		base.UpdatePlayerAnimator( controller, renderer );
		var age = BoardAge();
		if ( age >= 1.12f ) ReleaseDoorFrame();
		if ( age >= 1.52f || !renderer.IsValid() || !SeatPosition.IsValid() ) return;
		var seat = SeatPosition.LocalPosition;
		renderer.WorldPosition = WorldPosition + WorldRotation * SatelliteCabinBoarding.Feet( age, seat );
		renderer.WorldRotation = WorldRotation * Rotation.FromYaw( SatelliteCabinBoarding.Facing( age ) );
		if ( age < 1.14f ) renderer.Set( "sit", "not_sitting" );
		renderer.Set( "duck", SatelliteCabinBoarding.Duck( age ) );
		if ( age >= .63f && age < 1.12f )
		{
			_boardingHands = renderer;
			var gripRotation = Rotation.LookAt( WorldRotation.Up, -WorldRotation.Left );
			GripDoorFrame( renderer, "hand_left", new Vector3( 108f, 27f, 49f ), gripRotation );
			if ( age >= .77f )
				GripDoorFrame( renderer, "hand_right", new Vector3( 66f, 29f, 44f ), gripRotation );
		}
	}

	private void GripDoorFrame( SkinnedModelRenderer renderer, string hand, Vector3 at, Rotation rotation )
	{
		var point = WorldPosition + WorldRotation * at;
		var target = renderer.WorldTransform.ToLocal( new Transform( point, rotation ) );
		renderer.Animation.Parameters.TrySet( $"ik.{hand}", target );
		renderer.Animation.Parameters.TrySet( $"ik.{hand}.enabled", true );
	}

	private void ReleaseDoorFrame()
	{
		if ( !_boardingHands.IsValid() ) return;
		_boardingHands.Animation.Parameters.TrySet( "ik.hand_left.enabled", false );
		_boardingHands.Animation.Parameters.TrySet( "ik.hand_right.enabled", false );
		_boardingHands = null;
	}

	public override Transform CalculateEyeTransform( PlayerController player )
	{
		var nose = WorldRotation.Forward;
		var cockpit = WorldPosition + WorldRotation * CockpitOffset;
		if ( _cockpit ) return new Transform( cockpit, WorldRotation );
		var desired = cockpit - nose * ChaseDistance + Vector3.Up * (ChaseDistance * .26f);
		var target = cockpit + nose * 800f;
		var boarding = 1f - SatelliteCabinBoarding.Ease( BoardAge(), 1.5f, 1.94f );
		if ( boarding > 0f )
		{
			desired = Vector3.Lerp( desired, WorldPosition + WorldRotation * new Vector3( 180f, 226f, 112f ), boarding );
			target = Vector3.Lerp( target, WorldPosition + WorldRotation * new Vector3( 83f, 19f, 29f ), boarding );
		}
		var trace = Scene.Trace.Sphere( 8f, cockpit, desired ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		var position = trace.StartedSolid ? cockpit : trace.Hit ? trace.EndPosition + trace.Normal * 4f : desired;
		return new Transform( position, Rotation.LookAt( target - position ) );
	}

	private void UpdateSight()
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() || _hud is null ) return;
		if ( !HasWeapons ) { _hud.SetSight( Vector2.Zero, true ); return; }
		var point = WorldPosition + WorldRotation * MuzzleOffset;
		if ( Weapon == SatelliteAirWeapon.Bombs )
		{
			// The drop marker is a terrain projection, independent of chase-camera distance.
			var origin = WorldPosition - WorldRotation.Up * 17f;
			var velocity = FlightVelocity + Vector3.Down * 65f;
			var previous = origin;
			var found = false;
			for ( var i = 1; i <= 24; i++ )
			{
				var seconds = i * .25f;
				var next = SatelliteAircraftProjectile.DropAt( Scene.PhysicsWorld.Gravity, origin, velocity, seconds );
				var contact = Scene.Trace.Ray( previous, next ).IgnoreGameObjectHierarchy( GameObject )
					.IgnoreGameObjectHierarchy( _localPilot.GameObject ).WithoutTags( "trigger", "satellite_fx", "sky" ).Run();
				if ( contact.StartedSolid ) break;
				if ( contact.Hit ) { point = contact.EndPosition; found = true; break; }
				previous = next;
			}
			if ( !found ) { _hud.SetSight( Vector2.Zero, true ); return; }
		}
		else point += WorldRotation.Forward * 2300f;
		_hud.SetSight( camera.PointToScreenNormal( point, out var behind ), behind );
	}

	protected override void OnDestroy()
	{
		ReleaseDoorFrame();
		ChangeLocalPilot( null );
		StopEngineAudio();
		base.OnDestroy();
	}
	protected override void OnDisabled() { StopLocalFeedback(); StopEngineAudio(); base.OnDisabled(); }
}
