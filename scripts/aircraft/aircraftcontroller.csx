using Sandbox;

public enum AircraftLifecycle { Off, Starting, Running, Emergency, Wreck, Stopping }

[Title( "Aircraft Controller" ), Icon( "flight" )]
public sealed class AircraftController : BaseChair, Global.IPlayerEvents, Component.IPressable
{
	[Property] public string DisplayName { get; set; }
	[Property] public float ProfileMass { get; set; }
	[Property] public float ProfileHullDurability { get; set; }
	[Property] public float ProfileGearHeight { get; set; }
	[Property] public float ProfileThrustAcceleration { get; set; }
	[Property] public int ProfileSeatCount { get; set; }
	[Property] public float CruiseLimit { get; set; }
	[Property] public float EnginePitch { get; set; }
	[Property] public AircraftKind Kind { get; set; }
	public bool IsOpponent => GameObject.Tags.Has( "st_opponent" );
	private SatelliteAirOpponent _computer;
	public bool IsJet => Kind == AircraftKind.Fighter1 || Kind == AircraftKind.Fighter2 || Kind == AircraftKind.Fighter3;
	[Property] public GameObject EntryPoint { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public int DifficultyMode { get; set; } = 1;
	public AircraftDifficulty Difficulty { get => (AircraftDifficulty)DifficultyMode; set => DifficultyMode = (int)MathX.Clamp( (int)value, 0, 2 ); }
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Wind { get; set; }
	[Sync( SyncFlags.FromHost )] public bool EngineOn { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Hover { get; set; }
	[Sync( SyncFlags.FromHost )] public bool GearUp { get; set; }
	[Sync( SyncFlags.FromHost )] public int LostRotors { get; set; }
	[Sync( SyncFlags.FromHost )] public bool DoorOpen { get; set; }
	[Sync( SyncFlags.FromHost )] public float Spool { get; set; }
	[Sync( SyncFlags.FromHost )] public float Throttle { get; set; }
	[Sync( SyncFlags.FromHost )] public float Afterburner { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Fuel { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public AircraftLifecycle State { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Velocity { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Grounded { get; set; }
	[Sync( SyncFlags.FromHost )] public bool SettledWreck { get; private set; }
	private float _supportedTime;
	[Sync( SyncFlags.FromHost )] public float Altitude { get; set; }
	[Sync( SyncFlags.FromHost )] public int ControlSession { get; set; }
	private AircraftConfiguration _configuration;
	private int _profileRevision;
	private AircraftKind _configurationKind;
	public AircraftConfiguration Configuration
	{
		get
		{
			if ( _configuration is null || _configurationKind != Kind || _profileRevision != 29 )
			{
				_configuration = AircraftConfiguration.For( Kind );
				if ( !string.IsNullOrWhiteSpace( DisplayName ) ) _configuration.Name = DisplayName;
				if ( CruiseLimit > 0f ) _configuration.MaxSpeed = MathX.Clamp( CruiseLimit, 100f, 5000f );
				if ( EnginePitch > 0f ) _configuration.AudioPitch = MathX.Clamp( EnginePitch, .5f, 2f );
				if ( ProfileMass > 0 )
				{
					var mass = MathX.Clamp( ProfileMass, 100f, 200000f );
					_configuration.Inertia *= mass / _configuration.Mass;
					_configuration.Mass = mass;
				}
				if ( ProfileHullDurability > 0 ) _configuration.HullDurability = MathX.Clamp( ProfileHullDurability, 50, 50000 );
				if ( ProfileGearHeight > 0 ) _configuration.GearHeight = MathX.Clamp( ProfileGearHeight, 1, 400 );
				if ( ProfileThrustAcceleration > 0 ) _configuration.ThrustAcceleration = MathX.Clamp( ProfileThrustAcceleration, 1, 10000 );
				if ( ProfileSeatCount > 0 ) _configuration.SeatCount = (int)MathX.Clamp( ProfileSeatCount, 1, 16 );
				_configurationKind = Kind;
				_profileRevision = 29;
			}
			return _configuration;
		}
	}
	public Rigidbody Body { get; private set; }
	public AircraftDamageSystem Damage { get; private set; }
	public AircraftAbilitySystem Abilities { get; private set; }
	// BaseChair.GetOccupant searches the entire hierarchy, including passenger seats.
	// Authority must come only from the pilot anchor, never from that broad native helper.
	public PlayerController PilotController
	{
		get
		{
			var occupant = FindPilot();
			return occupant.IsValid() && occupant == _departingPilot && (float)_pilotDeparture > 0f ? null : occupant;
		}
	}
	private PlayerController FindPilot()
	{
		if ( !SeatPosition.IsValid() || SeatPosition.Children.Count == 0 ) return null;
		foreach ( var occupant in SeatPosition.GetComponentsInChildren<PlayerController>( true ) )
			if ( occupant.GameObject.Parent == SeatPosition ) return occupant;
		return null;
	}
	public Player Pilot { get { var occupant = PilotController; return occupant.IsValid() ? occupant.GetComponent<Player>() : null; } }
	public Vector3 Axes { get; private set; }
	public float Collective { get; private set; }
	internal float WheelBrake { get; private set; }
	public float Airspeed => (Velocity - Wind).Length;
	public float VerticalSpeed => Velocity.z * .0254f;
	public bool Cockpit { get; private set; }
	private Vector3 _requestedAxes;
	private float _requestedCollective;
	private bool _afterburnerHeld;
	private bool _autonomousTakeoff;
	private float _takeoffStartZ;
	private const int ExitWithClimb = 64;
	private bool _trigger;
	private bool _triggerPressed;
	private int _sentSequence;
	private int _receivedSequence = -1;
	private int _sentTriggerSequence;
	private int _receivedTriggerSequence = -1;
	private bool _localTriggerHeld;
	private TimeSince _inputAge;
	private TimeUntil _sendIn;
	private TimeUntil _actionIn;
	private TimeUntil _gearActionIn;
	private TimeUntil _gearRequest;
	private bool _gearHeld;
	private AircraftAnimationBridge _gearBridge;
	private AircraftAnimationBridge GearBridge
	{
		get
		{
			if ( !_gearBridge.IsValid() ) _gearBridge = GetComponent<AircraftAnimationBridge>();
			return _gearBridge;
		}
	}
	public bool CanToggleGear => GearBridge.IsValid() && GearBridge.HasGear && !GearBridge.FixedGear &&
		Damage.IsValid() && !Damage.Destroyed && (GearUp || (!Grounded && !GearBridge.WheelSupported && !HasGroundSupport( 1f )));
	public string GearStatus
	{
		get
		{
			var bridge = GearBridge;
			if ( Kind == AircraftKind.Ka27M ) return "FIXED";
			if ( !bridge.IsValid() || !bridge.HasGear ) return "";
			if ( bridge.FixedGear ) return "FIXED";
			if ( GearUp ) return bridge.GearProgress >= .999f ? "GEAR UP" : "RAISING";
			return bridge.GearProgress <= .001f ? "GEAR DN" : "LOWERING";
		}
	}
	private TimeUntil _telemetryIn;
	private PlayerController _hostPilot;
	private PlayerController _localPilot;
	private GameObject _hudRoot;
	private AircraftHUD _hud;
	private SatelliteAircraftCamera _camera;
	private Vector2 _mouseDeflection; // Local pitch/yaw displacement; returns to center like WAC's pilot view.
	private bool _mouseSteering;
	private bool _usingController;
	private bool _freeLook;
	private bool _inputBlocked;
	private int _localSession = -1;
	private Vector3 _localAxes;
	private float _originalFov;
	private PlayerController _reservedPilot;
	private TimeUntil _pilotReservation;
	private PlayerController _departingPilot;
	private TimeUntil _pilotDeparture;
	private SoundHandle _modeAudio;
	private TimeUntil _modeIn;
	private bool _hoverAudioObserved;
	private bool _hoverAudioState;

	protected override void OnStart()
	{
		base.OnStart();
		AllowWeapons = false;
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>( true ) )
			seat.AllowWeapons = false;
		Body = GetComponent<Rigidbody>();
		Damage = GetComponent<AircraftDamageSystem>();
		Abilities = GetComponent<AircraftAbilitySystem>();
		_camera = new SatelliteAircraftCamera();
		if ( Networking.IsHost && Body.IsValid() )
		{
			AlignNativeSpawnHeight();
			AircraftFlightPhysics.Configure( this );
		}
	}

	private void AlignNativeSpawnHeight()
	{
		if ( EngineOn || State != AircraftLifecycle.Off || WorldRotation.Up.z < .99999f ||
			Body.Velocity.LengthSquared >= .01f || Body.AngularVelocity.LengthSquared >= .0001f ) return;

		// Native spawn bounds may omit separately animated wheels. Only raise
		// intersecting gear, never pull an airborne or elevated spawn down.
		var height = Configuration.GearHeight;
		var raise = 0f;
		foreach ( var contact in GetComponents<BoxCollider>() )
		{
			if ( contact.IsTrigger || contact.Center.z >= 0f || contact.Scale.z > 10.1f ) continue;
			var axis = WorldPosition + WorldRotation * contact.Center.WithZ( 0f );
			var hit = Scene.Trace.Ray( axis + Vector3.Up * 4f, axis - Vector3.Up * (height + 2f) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .65f ) continue;
			var correction = hit.EndPosition.z + height + 1f - axis.z;
			if ( correction > raise ) raise = correction;
		}
		if ( raise > 0f ) WorldPosition += Vector3.Up * raise;
	}

	// Some cockpits are farther from the root than the entire length of a fighter.
	// Measure reach at the part the player sees, or at either cockpit entrance.
	private const float BoardingReach = 220f;
	private bool NearDoor( PlayerController pc )
	{
		if ( (pc.EyePosition - SeatPosition.WorldPosition).LengthSquared <= BoardingReach * BoardingReach ) return true;
		if ( !EntryPoint.IsValid() ) return false;
		var entry = EntryPoint.WorldPosition;
		var side = WorldRotation.Left;
		var opposite = entry - side * (2f * Vector3.Dot( entry - WorldPosition, side ));
		return (pc.WorldPosition - entry).LengthSquared < 22500f || (pc.WorldPosition - opposite).LengthSquared < 22500f;
	}

	private bool OwnHull( GameObject hit ) => hit.IsValid() && (hit == GameObject ||
		(!hit.GetComponentInParent<Player>().IsValid() && hit.GetComponentInParent<AircraftController>() == this));

	private bool DoorVisible( PlayerController pc )
	{
		if ( !pc.IsValid() || !SeatPosition.IsValid() ) return false;
		var eye = pc.EyeTransform;
		var forward = eye.Rotation.Forward;
		var ray = Scene.Trace.Ray( eye.Position, eye.Position + forward * BoardingReach )
			.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( ray.Hit && OwnHull( ray.GameObject ) ) return true;
		if ( ray.Hit && ray.GameObject.IsValid() && ray.GameObject.GetComponentInParent<AircraftController>().IsValid() ) return false;
		if ( ray.StartedSolid || !NearDoor( pc ) ) return false;

		// The rendered canopy can extend well outside the simplified collision mesh.
		// Follow the vertical extent of the cockpit even when looking up from below.
		var destination = SeatPosition.WorldPosition;
		var top = EyePosition.IsValid() ? EyePosition.WorldPosition.z : destination.z + 60f;
		var distance = (destination - eye.Position).WithZ( 0f ).Length;
		var bottom = destination.z < eye.Position.z ? destination.z : eye.Position.z;
		destination = destination.WithZ( MathX.Clamp( eye.Position.z + forward.z * distance,
			bottom, top > eye.Position.z ? top : eye.Position.z ) );
		var delta = destination - eye.Position;
		if ( delta.Length < 1f || Vector3.Dot( forward, delta.Normal ) < .38f ) return false;
		var hit = Scene.Trace.Ray( eye.Position, destination ).IgnoreGameObjectHierarchy( pc.GameObject )
			.WithoutTags( "trigger", "satellite_fx" ).Run();
		return !hit.StartedSolid && (!hit.Hit || OwnHull( hit.GameObject ));
	}

	private void CheckDoorUse()
	{
		if ( IsOpponent ) return;
		if ( !SeatPosition.IsValid() || !Damage.IsValid() || Damage.Destroyed || Damage.Falling || Mouse.Visible || Input.Suppressed ) return;
		var actor = Scene.Get<SatelliteMapSystem>().Cache.Local;
		if ( !actor.IsValid() || actor.Health <= 0 ) return;
		if ( (actor.WorldPosition - WorldPosition).LengthSquared > 1600f * 1600f &&
			(actor.WorldPosition - SeatPosition.WorldPosition).LengthSquared > 500f * 500f &&
			(!EntryPoint.IsValid() || (actor.WorldPosition - EntryPoint.WorldPosition).LengthSquared > 500f * 500f) ) return;
		var pc = actor.Controller;
		if ( !pc.IsValid() || !pc.Enabled || pc.Hovered.IsValid() || pc.Pressed.IsValid() ||
			pc.GetComponentInParent<BaseChair>( true ).IsValid() ) return;
		// A vehicle mod can leave native pressing disabled after dismount.
		// Only handle our own Use while back on foot. Never change the global flag.
		if ( !pc.EnablePressing && (!pc.UseInputControls || !pc.UseCameraControls || !pc.Body.IsValid() ||
			!pc.Body.Enabled) ) return;
		var use = string.IsNullOrWhiteSpace( pc.UseButton ) ? "use" : pc.UseButton;
		var pressed = Input.Pressed( use );
		if ( !pressed && !NearDoor( pc ) && (pc.WorldPosition - WorldPosition).LengthSquared > 450f * 450f ) return;
		var e = new Component.IPressable.Event { Source = pc };
		var hint = GetTooltip( e );
		if ( !hint.HasValue ) return;
		if ( pc.Tooltips.Count == 0 ) pc.Tooltips.Add( hint.Value );
		if ( pressed ) TryBoard( e );
		return;
	}

	internal bool CanBoard( PlayerController player )
	{
		if ( IsOpponent ) return false;
		if ( !player.IsValid() || !Enabled || !GameObject.Enabled || !Damage.IsValid() || Damage.Destroyed || Damage.Falling ||
			player.GetComponentInParent<BaseChair>( true ).IsValid() ) return false;
		var actor = player.GetComponent<Player>();
		return actor.IsValid() && actor.Health > 0f && !Player.IsHeld( actor.GameObject ) && Body.IsValid() && WorldRotation.Up.z > .1f && DoorVisible( player );
	}

	private bool PilotAvailable( PlayerController player ) => SeatPosition.IsValid() && SeatPosition.Enabled && !FindPilot().IsValid() &&
		(!_reservedPilot.IsValid() || _reservedPilot == player || (float)_pilotReservation <= 0f);

	public override bool CanEnter( PlayerController player )
	{
		if ( !CanBoard( player ) || !PilotAvailable( player ) ) return false;
		AircraftSeatSafety.Arm( player );
		if ( Networking.IsHost && Rpc.Caller is not null && player.Network.Owner == Rpc.Caller )
			return ReservePilotSeat( player );
		return true;
	}

	// Reserve before the owner's Sit RPC returns its parent change to the host.
	// A timeout releases an abandoned reservation without trusting client state.
	public bool ReservePilotSeat( PlayerController player )
	{
		if ( IsOpponent ) return false;
		if ( !Networking.IsHost || !player.IsValid() || !Enabled || !GameObject.Enabled || !SeatPosition.IsValid() || !SeatPosition.Enabled ||
			FindPilot().IsValid() || !Damage.IsValid() || Damage.Destroyed || Damage.Falling || (!ContainsRider( player ) && !CanBoard( player )) ||
			(_reservedPilot.IsValid() && _reservedPilot != player && (float)_pilotReservation > 0f) ) return false;
		_reservedPilot = player;
		_pilotReservation = 3f;
		return true;
	}

	public override bool CanLeave( PlayerController player ) => player.IsValid() && player == PilotController && CanDisembark;
	private BaseChair BoardingSeat( Component.IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return null;
		var pc = e.Source.GameObject.GetComponentInParent<PlayerController>( true );
		if ( !CanBoard( pc ) ) return null;
		if ( PilotAvailable( pc ) ) return this;
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>() )
			if ( seat.Aircraft == this && seat.Available( pc ) ) return seat;
		return null;
	}
	// Workshop's script parser rejects the 'new' member modifier. Route both
	// native interaction and the extended cockpit reach through the same seat choice.
	bool IPressable.CanPress( IPressable.Event e ) => BoardingSeat( e ).IsValid();
	bool IPressable.Press( IPressable.Event e ) => TryBoard( e );

	private bool TryBoard( Component.IPressable.Event e )
	{
		var seat = BoardingSeat( e );
		if ( !seat.IsValid() ) return false;
		if ( seat == this ) return base.Press( e );
		return seat.Press( e );
	}
	public override Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		var seat = BoardingSeat( e );
		if ( !seat.IsValid() ) return null;
		var caption = seat == this ? "Enter pilot seat" : $"Enter passenger seat {AircraftPassengerSeat.Number( this, seat )}";
		return new Component.IPressable.Tooltip( TooltipTitle, TooltipIcon, caption, true, this );
	}
	[Rpc.Host]
	private void ChooseSeat( int number, int session )
	{
		if ( !AuthenticatedPilot() || PilotController != _hostPilot || session != ControlSession || (float)_actionIn > 0f ) return;
		_actionIn = .25f;
		AircraftPassengerSeat.Transfer( this, null, PilotController, number );
	}
	public bool SafeToExit => Body.IsValid() && Body.Velocity.Length < 110f && Grounded;
	// Exit restrictions are independent of boarding a moving vehicle.
	public bool CanDisembark => Body.IsValid() && Damage.IsValid() && (Damage.Destroyed
		? SettledWreck && Body.Velocity.LengthSquared < 100f && Body.AngularVelocity.LengthSquared < .01f
		: !Grounded || SafeToExit);

	private TimeUntil _standbyIn;
	private void CheckWreckSupport( float dt )
	{
		var supported = Damage.Destroyed && Body.Velocity.LengthSquared < 100f && Body.AngularVelocity.LengthSquared < .01f && HasGroundSupport( 3f );
		_supportedTime = supported ? _supportedTime + dt : 0f;
		SettledWreck = _supportedTime >= .6f;
	}

	internal bool HasGroundSupport( float clearance )
	{
		// Check the solid bodies at their current position, excluding seat triggers.
		foreach ( var collider in GetComponents<Collider>() )
		{
			if ( collider.GameObject != GameObject || collider.IsTrigger || !collider.Enabled ) continue;
			var bounds = collider.GetWorldBounds();
			var foot = bounds.Center.WithZ( bounds.Mins.z );
			var hit = Scene.Trace.Ray( foot + Vector3.Up * 8f, foot + Vector3.Down * clearance )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
			if ( hit.Hit && !hit.StartedSolid && hit.Normal.z > .5f ) return true;
		}
		return false;
	}

	private void ResetPilotInput()
	{
		ControlSession++;
		_gearActionIn = 0f;
		_gearRequest = 0f;
		_receivedSequence = -1;
		_receivedTriggerSequence = -1;
		_inputAge = 1f;
		_requestedAxes = Vector3.Zero;
		_requestedCollective = 0f;
		_afterburnerHeld = false;
		Afterburner = 0f;
		Axes = Vector3.Zero;
		Collective = 0f;
		_trigger = false;
		_triggerPressed = false;
		_telemetryIn = 0f;
	}

	private void LeaveControls( bool climb )
	{
		_autonomousTakeoff = Configuration.Rotorcraft && climb && EngineOn && Grounded && Fuel > 0f && Damage.IsValid() && !Damage.Destroyed;
		if ( _autonomousTakeoff ) _takeoffStartZ = WorldPosition.z;
		if ( Grounded && !_autonomousTakeoff && !Configuration.Rotorcraft ) Throttle = 0f;
		Hover = false;
		_hostPilot = null;
		ResetPilotInput();
	}

	// Seat transfers and forced exits have no explicit takeoff intent.
	public void EjectPilot( PlayerController player ) => ExitPilotSeat( player, false );

	private void ExitPilotSeat( PlayerController player, bool climb )
	{
		if ( !Networking.IsHost || !player.IsValid() || player != FindPilot() ) return;
		_reservedPilot = null;
		_pilotReservation = 0f;
		_departingPilot = player;
		_pilotDeparture = 3f;
		LeaveControls( climb );
		using ( Rpc.FilterInclude( player.Network.Owner ) ) ReleasePilot( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ReleasePilot( PlayerController player )
	{
		if ( !player.IsValid() || player != FindPilot() ) return;
		var exit = FindBestExitPoint();
		player.GameObject.SetParent( null, true );
		player.WorldPosition = exit;
		var eye = player.EyeAngles;
		player.EyeAngles = (WorldRotation.Inverse * Rotation.From( eye.pitch, eye.yaw, eye.roll )).Angles();
		// Destroying a chair can skip native seat cleanup; do not leave its owner nonphysical.
		if ( player.Body.IsValid() ) player.Body.Enabled = true;
		if ( player.ColliderObject.IsValid() ) player.ColliderObject.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) { _modeAudio?.Stop( .04f ); _modeAudio = null; _hoverAudioObserved = false; return; }
		var pilot = Pilot;
		var local = pilot.IsValid() && pilot.IsLocalPlayer && pilot.Health > 0f ? pilot.Controller : null;
		if ( pilot.IsValid() && pilot.IsLocalPlayer ) AircraftSeatLock.Ensure( pilot );
		if ( local != _localPilot ) ChangeLocalPilot( local );
		if ( !local.IsValid() ) { CheckDoorUse(); return; }
		ReadLocalInput();
		// Confirm the synchronized state; pressing a rejected hover command is silent.
		// Share the camera cue's debounce so two mode changes in one frame cannot stack.
		if ( _hoverAudioObserved && Hover != _hoverAudioState ) PlayModeAudio();
		_hoverAudioState = Hover;
		_hoverAudioObserved = true;
		EnsurePilotHud();
	}

	internal void UpdatePilotHud( bool cockpitCamera )
	{
		if ( _hud is not null ) _hud.UpdateAircraft( this, cockpitCamera );
	}

	private void PlayModeAudio()
	{
		if ( (float)_modeIn > 0f ) return;
		_modeIn = .12f;
		_modeAudio?.Stop( .04f );
		_modeAudio = SatelliteSpatialAudio.PlayLocal( "ui_mode", .2f );
	}

	private void ChangeLocalPilot( PlayerController local )
	{
		_modeAudio?.Stop( .04f ); _modeAudio = null;
		_modeIn = 0f;
		_hoverAudioObserved = false;
		_camera?.Reset();
		if ( _localPilot.IsValid() )
		{
			if ( Scene.Camera.IsValid() && _originalFov > 0f ) Scene.Camera.FieldOfView = _originalFov;
		}
		_hudRoot?.Destroy();
		_hudRoot = null;
		_hud = null;
		_localPilot = local;
		_mouseDeflection = Vector2.Zero;
		_mouseSteering = false;
		_usingController = Input.UsingController;
		_freeLook = false;
		_inputBlocked = false;
		_localSession = ControlSession;
		_localAxes = Vector3.Zero;
		_sentSequence = 0;
		_sendIn = 0f;
		if ( !local.IsValid() ) return;
		Cockpit = false;
		_originalFov = Scene.Camera.IsValid() ? Scene.Camera.FieldOfView : 0f;
	}

	private void EnsurePilotHud()
	{
		if ( !_hudRoot.IsValid() )
		{
			_hud = null;
			_hudRoot = new GameObject( GameObject, true, "Aircraft local instruments" );
			_hudRoot.Flags |= GameObjectFlags.NotSaved;
			_hudRoot.NetworkMode = NetworkMode.Never;
			_hudRoot.Components.Create<AircraftCameraSettings>();
		}
		if ( _hud is not null && _hud.Parent is not null ) return;
		// The native root can arrive a frame after the seat, or survive a script reload.
		var screen = _hudRoot.GetComponent<ScreenPanel>( true );
		if ( !screen.IsValid() ) screen = _hudRoot.Components.Create<ScreenPanel>();
		screen.ZIndex = 22;
		_hud = null;
		var root = screen.GetPanel();
		if ( root is null ) return;
		foreach ( var child in root.Children )
			if ( child is AircraftHUD existing ) { _hud = existing; return; }
		_hud = root.AddChild<AircraftHUD>();
	}

	private float KeyAxis( int negative, int positive ) => (AircraftPreferences.Down( positive ) ? 1f : 0f) - (AircraftPreferences.Down( negative ) ? 1f : 0f);
	private static float Axis( float value, float sensitivity, bool invert )
	{
		if ( !float.IsFinite( value ) ) return 0f;
		var magnitude = value < 0f ? -value : value;
		var zone = AircraftPreferences.Current.Deadzone;
		if ( magnitude <= zone ) return 0f;
		return MathX.Clamp( (value > 0f ? 1f : -1f) * (magnitude - zone) / (1f - zone) * sensitivity * (invert ? -1f : 1f), -1f, 1f );
	}

	private void ReadLocalInput()
	{
		if ( _localSession != ControlSession )
		{
			_hoverAudioObserved = false;
			_localSession = ControlSession;
			_mouseDeflection = Vector2.Zero;
			_localAxes = Vector3.Zero;
			_sentSequence = 0;
			_sentTriggerSequence = 0;
			_localTriggerHeld = false;
			_sendIn = 0f;
		}
		if ( Mouse.Visible || Input.Suppressed )
		{
			SendTriggerTransition( false );
			_mouseDeflection = Vector2.Zero;
			_mouseSteering = false;
			_localAxes = Vector3.Zero;
			if ( !_inputBlocked || (float)_sendIn <= 0f ) SendInput( Vector3.Zero, 0f, false );
			_gearHeld = AircraftPreferences.Down( 17 );
			_inputBlocked = true;
			return;
		}
		if ( _inputBlocked ) _sendIn = 0f;
		_inputBlocked = false;
		var requestedSeat = AircraftPassengerSeat.NumberKey();
		if ( requestedSeat > 0 ) { ChooseSeat( requestedSeat, ControlSession ); return; }
		if ( AircraftPreferences.Pressed( 12 ) )
		{
			Cockpit = !Cockpit;
			PlayModeAudio();
		}
		var held = AircraftPreferences.Down( 17 );
		var gearEdge = held && !_gearHeld;
		_gearHeld = held;
		var actions = (AircraftPreferences.Pressed( 0 ) ? 1 : 0) | (AircraftPreferences.Pressed( 9 ) ? 2 : 0) |
			(AircraftPreferences.Pressed( 10 ) ? 4 : 0) | (AircraftPreferences.Pressed( 13 ) ? 8 : 0) |
			(AircraftPreferences.Pressed( 15 ) ? 16 : 0) | (AircraftPreferences.Pressed( 16 ) ? 32 : 0) | (gearEdge ? 128 : 0);
		var climb = KeyAxis( 2, 1 );
		// Carry the key state with the reliable exit, even between two analog input packets.
		if ( (actions & 8) != 0 && climb > 0f ) actions |= ExitWithClimb;
		if ( actions != 0 ) PilotActions( actions, (int)AircraftPreferences.Current.Difficulty, ControlSession );
		var axes = new Vector3( 0f, KeyAxis( 3, 4 ), KeyAxis( 5, 6 ) );
		if ( Input.UsingController )
		{
			axes.x += Input.AnalogMove.x;
			axes.y -= Input.AnalogMove.y;
			// AnalogLook is a per-frame angle. Normalize by the engine's standard
			// 270 deg/s rate, retaining the player's general controller look sensitivity.
			// Preferences/InputAnalog types are unavailable to addon Breen scripts.
			var yawScale = Time.Delta * 270f;
			if ( !AircraftPreferences.Down( 14 ) && yawScale > .000001f ) axes.z += Input.AnalogLook.yaw / yawScale;
		}
		axes = new Vector3( Axis( axes.x, AircraftPreferences.Current.PitchSensitivity, AircraftPreferences.Current.InvertPitch ),
			Axis( axes.y, AircraftPreferences.Current.RollSensitivity, AircraftPreferences.Current.InvertRoll ),
			Axis( axes.z, AircraftPreferences.Current.YawSensitivity, AircraftPreferences.Current.InvertYaw ) );
		var freeLook = AircraftPreferences.Down( 14 );
		var steering = !freeLook && !Input.UsingController && AircraftPreferences.Current.MouseMode != 0;
		if ( steering != _mouseSteering || Input.UsingController != _usingController || freeLook != _freeLook )
		{
			_mouseDeflection = Vector2.Zero;
			_localAxes = Vector3.Zero;
			_sendIn = 0f;
		}
		_mouseSteering = steering;
		_usingController = Input.UsingController;
		_freeLook = freeLook;
		if ( steering ) axes = FollowMouseDirection( axes, Input.MouseDelta );
		var attitude = WorldRotation.Angles();
		if ( AircraftPreferences.Down( 7 ) )
		{
			axes.x = MathX.Clamp( -attitude.pitch * .06f, -1f, 1f );
			axes.y = MathX.Clamp( -attitude.roll * .06f, -1f, 1f );
		}
		var follow = 1f - MathX.ExponentialDecay( 1f, 0f, AircraftPreferences.Current.Smoothing * .6931472f, Time.Delta );
		_localAxes = Vector3.Lerp( _localAxes, axes, follow );
		var power = climb;
		if ( climb < 0f && Configuration.Rotorcraft && !Grounded )
		{
			var descentRate = Altitude >= 0f && Altitude < 3f ? -24f : -140f;
			power = MathX.Clamp( (descentRate - Velocity.z) * .008f, -.65f, .4f );
		}
		SendTriggerTransition( AircraftPreferences.Down( 11 ) );
		if ( (float)_sendIn <= 0f ) SendInput( _localAxes, power, IsJet && AircraftPreferences.Down( 8 ) && !AircraftPreferences.Down( 2 ) );
	}

	private Vector3 FollowMouseDirection( Vector3 manual, Vector2 pixels )
	{
		var dt = Time.Delta;
		if ( !float.IsFinite( dt ) || dt <= 0f ) return manual;
		if ( !float.IsFinite( pixels.x ) ) pixels.x = 0f;
		if ( !float.IsFinite( pixels.y ) ) pixels.y = 0f;
		var prefs = AircraftPreferences.Current;
		// Integrate a local mouse offset with a 6/s return to center. The exact
		// constant-velocity step keeps the same mouse response at different frame rates.
		var decay = MathX.ExponentialDecay( 1f, 0f, .11552453f, dt );
		var motion = .15f * (1f - decay) / (6f * dt);
		_mouseDeflection.x = MathX.Clamp( _mouseDeflection.x * decay + pixels.y * motion * prefs.PitchSensitivity * (prefs.InvertPitch ? -1f : 1f), -20f, 20f );
		_mouseDeflection.y = MathX.Clamp( _mouseDeflection.y * decay + pixels.x * motion * prefs.YawSensitivity * (prefs.InvertYaw ? -1f : 1f), -20f, 20f );
		var direction = Rotation.From( _mouseDeflection.x, -_mouseDeflection.y, 0f ).Forward;
		manual.x = MathX.Clamp( manual.x - direction.z * 6.666667f, -1f, 1f );
		manual.z = MathX.Clamp( manual.z - direction.y * 6.666667f, -1f, 1f );
		return manual;
	}

	private void SendInput( Vector3 axes, float collective, bool burn )
	{
		_sendIn = .05f;
		PilotInput( axes, collective, burn, ++_sentSequence, ControlSession );
	}

	private void SendTriggerTransition( bool trigger )
	{
		if ( trigger == _localTriggerHeld ) return;
		_localTriggerHeld = trigger;
		PilotTrigger( trigger, ++_sentTriggerSequence, ControlSession );
	}

	private bool AuthenticatedPilot()
	{
		var pilot = Pilot;
		return pilot.IsValid() && pilot.Health > 0f && Rpc.Caller is not null && pilot.Network.Owner == Rpc.Caller;
	}

	private static float FiniteAxis( float value ) => float.IsFinite( value ) ? MathX.Clamp( value, -1f, 1f ) : 0f;

	[Rpc.Host( NetFlags.Unreliable )]
	private void PilotInput( Vector3 axes, float collective, bool burn, int sequence, int session )
	{
		if ( !AuthenticatedPilot() || PilotController != _hostPilot || session != ControlSession || sequence <= _receivedSequence ) return;
		_receivedSequence = sequence;
		_requestedAxes = new Vector3( FiniteAxis( axes.x ), FiniteAxis( axes.y ), FiniteAxis( axes.z ) );
		_requestedCollective = FiniteAxis( collective );
		_afterburnerHeld = IsJet && burn && _requestedCollective >= 0f;
		_inputAge = 0f;
	}

	[Rpc.Host]
	private void PilotTrigger( bool trigger, int sequence, int session )
	{
		if ( !AuthenticatedPilot() || PilotController != _hostPilot ) return;
		AcceptTriggerEdge( trigger, sequence, session );
	}

	private bool AcceptTriggerEdge( bool trigger, int sequence, int session )
	{
		if ( session != ControlSession || sequence <= _receivedTriggerSequence ) return false;
		_receivedTriggerSequence = sequence;
		if ( trigger && !_trigger ) _triggerPressed = true;
		_trigger = trigger;
		return true;
	}

	private bool ConsumeTriggerForAbilityTick()
	{
		var trigger = _trigger || _triggerPressed;
		_triggerPressed = false;
		return trigger;
	}

	[Rpc.Host]
	private void PilotActions( int actions, int difficulty, int session )
	{
		if ( !AuthenticatedPilot() || PilotController != _hostPilot || session != ControlSession ) return;
		// Seat changes take priority. Gear and other switches debounce independently.
		if ( (actions & 128) != 0 && (actions & 24) == 0 && (float)_gearActionIn <= 0f && GearBridge.IsValid() && GearBridge.HasGear && !GearBridge.FixedGear && !Damage.Destroyed )
		{
			_gearActionIn = .18f;
			_gearRequest = 0f;
			if ( CanToggleGear ) GearUp = !GearUp;
			else if ( Body.Velocity.z > 3f ) _gearRequest = .55f;
		}
		if ( (actions & 63) == 0 || (float)_actionIn > 0f ) return;
		_actionIn = .18f;
		if ( (actions & 8) != 0 )
		{
			if ( !CanDisembark ) return;
			ExitPilotSeat( PilotController, (actions & ExitWithClimb) != 0 );
			return;
		}
		if ( (actions & 16) != 0 ) { AircraftPassengerSeat.Transfer( this, null, PilotController, 0 ); return; }
		if ( (actions & 32) != 0 && SafeToExit ) { _autoDoors = false; DoorOpen = !DoorOpen; }
		if ( (actions & 1) != 0 && !Damage.Destroyed )
		{
			if ( !EngineOn && Grounded && difficulty >= 0 && difficulty <= 2 ) Difficulty = (AircraftDifficulty)difficulty;
			EngineOn = !EngineOn && Fuel > 0f && Damage.EngineEfficiency > .12f;
			if ( !EngineOn ) Hover = false;
		}
		if ( (actions & 2) != 0 && Configuration.Rotorcraft && EngineOn && Difficulty != AircraftDifficulty.Hardcore ) Hover = !Hover;
		if ( (actions & 4) != 0 ) Abilities.SelectNext();
	}

	private void UpdateHostAxes()
	{
		var follow = 1f - MathX.ExponentialDecay( 1f, 0f, .45f / Configuration.InputResponse, Time.Delta );
		Axes = Vector3.Lerp( Axes, _requestedAxes, follow );
		if ( Axes.LengthSquared < .000001f && _requestedAxes.LengthSquared < .000001f ) Axes = Vector3.Zero;
	}

	private int _cabinMask;
	private TimeUntil _doorClose;
	private bool _autoDoors;
	private void UpdateBoardingDoors( PlayerController pilot )
	{
		if ( !Abilities.IsValid() || !Abilities.Unarmed ) return;
		int mask = pilot.IsValid() ? 1 : 0;
		int bit = 2;
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>() )
		{
			if ( seat.Rider().IsValid() ) mask |= bit;
			bit *= 2;
		}
		if ( mask != _cabinMask && Body.Velocity.Length < 150f && !Damage.Destroyed )
		{
			if ( !DoorOpen || _autoDoors ) { _autoDoors = true; DoorOpen = true; _doorClose = 3.2f; }
		}
		_cabinMask = mask;
		if ( _autoDoors && (_doorClose <= 0f || Body.Velocity.Length > 195f || Damage.Destroyed) )
		{
			DoorOpen = false;
			_autoDoors = false;
		}
	}

	private void UpdateThrottle( float dt )
	{
		// Grounded includes a tolerance band. Require wheel support before braking.
		WheelBrake = _requestedCollective < 0f && Grounded && !GearUp && GearBridge.IsValid() &&
			GearBridge.GearProgress <= .001f && !Damage.Destroyed && (GearBridge.WheelSupported || HasGroundSupport( 1f )) ? -_requestedCollective : 0f;
		var canBurn = IsJet && EngineOn && _inputAge <= .35f && _requestedCollective >= 0f &&
			WheelBrake <= 0f && !Damage.Burning && Damage.EngineEfficiency >= .4f;
		var demand = canBurn && _afterburnerHeld;
		if ( (Grounded && !EngineOn) || WheelBrake > 0f ) Throttle = 0f;
		else if ( EngineOn || _requestedCollective < 0f )
		{
			// A burner request advances the lever to full power, with or without W.
			// Releasing the key leaves the lever at its current setting.
			var rate = _requestedCollective < 0f || IsJet ? .22f : .152f;
			Throttle = MathX.Clamp( Throttle + dt * (demand ? .82f : _requestedCollective * rate), 0f, 1f );
		}
		// Fade on release. Cut immediately on braking, failure or lost pilot input.
		var lit = demand && Spool >= .9f && Throttle >= .98f;
		Afterburner = canBurn ? MathX.Clamp( Afterburner + dt * (lit ? 1.6f : -3.2f), 0f, 1f ) : 0f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Game.IsPlaying || !Networking.IsHost || IsProxy || !Body.IsValid() ) return;
		if ( _departingPilot.IsValid() && (FindPilot() != _departingPilot || (float)_pilotDeparture <= 0f) ) _departingPilot = null;
		var pilot = PilotController;
		// Seat and damage events bypass the parked cadence immediately. Never freeze a
		// moving body, a pending salvo, AI, a fire, or any of the engine transitions.
		if ( Body.Sleeping && !EngineOn && Spool <= 0f && !pilot.IsValid() && !_hostPilot.IsValid() &&
			!IsOpponent && !_autonomousTakeoff && !Damage.Destroyed && !Damage.Falling && !Damage.Burning &&
			Damage.FuelLeak <= 0f && Abilities.PendingRounds == 0 && !_trigger && !_triggerPressed &&
			Wind.LengthSquared < .0001f && !_autoDoors && !DoorOpen )
		{
			if ( (float)_standbyIn > 0f ) return;
			_standbyIn = .12f;
		}
		UpdateBoardingDoors( pilot );
		if ( pilot.IsValid() ) { _reservedPilot = null; _pilotReservation = 0f; }
		if ( pilot != _hostPilot && !pilot.IsValid() )
		{
			// Native chair exits can detach the pilot without passing through PilotActions.
			var previous = _hostPilot.IsValid() ? _hostPilot.GetComponent<Player>() : null;
			if ( !previous.IsValid() || previous.Health <= 0f ) EngineOn = false;
			LeaveControls( false );
		}
		else if ( pilot != _hostPilot )
		{
			_hostPilot = pilot;
			_autonomousTakeoff = false;
			ResetPilotInput();
		}
		if ( pilot.IsValid() && (!Pilot.IsValid() || Pilot.Health <= 0f) ) { EngineOn = false; Hover = false; _inputAge = 1f; }
		if ( _inputAge > .35f )
		{
			_requestedAxes = Vector3.Zero;
			_requestedCollective = 0f;
			_afterburnerHeld = false;
			_trigger = _triggerPressed = false;
		}
		var dt = Time.Delta;
		Damage.Tick( dt );
		if ( Damage.RetireWreck() ) return;
		if ( Damage.Falling )
		{
			Afterburner = 0f;
			_trigger = _triggerPressed = false;
			_autonomousTakeoff = false;
			UpdateHostAxes();
			WheelBrake = 0f;
			Fuel = MathX.Clamp( Fuel - dt * (Spool * Configuration.FuelBurn * .01f + Damage.FuelLeak), 0f, 1f );
			Damage.Fall( dt );
			return;
		}
		CheckWreckSupport( dt );
		bool automated = IsOpponent && !pilot.IsValid() && !Damage.Destroyed && Abilities.IsValid();
		if ( automated )
		{
			_computer ??= new SatelliteAirOpponent();
			_computer.Think( this );
			_requestedAxes = _computer.Axes;
			_requestedCollective = _computer.Power;
			_afterburnerHeld = false;
			_inputAge = 0f;
			_trigger = _computer.Fire;
		}
		if ( Fuel <= 0f || Damage.EngineEfficiency < .08f || Damage.Destroyed ) { EngineOn = false; Hover = false; }
		if ( _autonomousTakeoff )
		{
			var height = Altitude >= 0f ? Altitude : (WorldPosition.z - _takeoffStartZ) * .0254f;
			if ( !EngineOn || (!Grounded && height >= 3f) ) _autonomousTakeoff = false;
			else
			{
				_requestedCollective = 1f;
			}
		}
		var smoothing = 1f - MathX.ExponentialDecay( 1f, 0f, (Configuration.Rotorcraft ? (_requestedCollective == 0f ? .59f : 1.55f) : .8f) / Configuration.InputResponse, dt );
		UpdateHostAxes();
		Collective += (_requestedCollective - Collective) * smoothing;
		Spool = MathX.Clamp( Spool + MathX.Clamp( (EngineOn ? 1f : 0f) - Spool, -dt * Configuration.SpoolDown, dt * Configuration.SpoolUp ), 0f, 1f );
		if ( Configuration.Rotorcraft )
			Throttle = MathX.Clamp( .55f + Collective * .40f, 0f, 1f );
		else
			UpdateThrottle( dt );
		var burnRate = Spool * Configuration.FuelBurn * .01f * (.4f + Throttle * .6f) * (1f + 3f * Afterburner);
		Fuel = MathX.Clamp( Fuel - dt * (burnRate + Damage.FuelLeak), 0f, 1f );
		State = Damage.Destroyed ? AircraftLifecycle.Wreck : Damage.EngineEfficiency < .4f || Damage.LiftEfficiency < .4f || Damage.ControlEfficiency < .4f || Damage.Burning ? AircraftLifecycle.Emergency :
			!EngineOn ? (Spool < .05f ? AircraftLifecycle.Off : AircraftLifecycle.Stopping) : Spool < .92f ? AircraftLifecycle.Starting : AircraftLifecycle.Running;
		// Leave the native body dynamic. Avoid waking a parked craft with repeated zero forces;
		// gravity, contacts and external impulses still act, and any movement resumes flight forces.
		var parked = !EngineOn && Spool <= .001f && Grounded && Wind.LengthSquared < .0001f &&
			!Damage.Destroyed && !Damage.Burning && Damage.FuelLeak <= 0f &&
			Body.Velocity.LengthSquared < .01f && Body.AngularVelocity.LengthSquared < .0001f &&
			!GetOccupant().IsValid();
		if ( (float)_telemetryIn <= 0f )
		{
			_telemetryIn = parked ? .5f : .1f;
			var floor = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 48000f )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
			Altitude = floor.Hit && !floor.StartedSolid ? MathX.Clamp( (WorldPosition.z - floor.EndPosition.z - Configuration.GearHeight) * .0254f, 0f, 1200f ) : -1f;
			// A parked airframe can pitch on its wheels. Its root then sits above the
			// nominal GearHeight even though the solid body is resting on the ground.
			var solidBottom = WorldPosition.z;
			foreach ( var collider in GetComponents<Collider>() )
				if ( collider.Enabled && !collider.IsTrigger )
				{
					var bottom = collider.GetWorldBounds().Mins.z;
					if ( bottom < solidBottom ) solidBottom = bottom;
				}
			var groundGap = floor.Hit ? solidBottom - floor.EndPosition.z : 10000f;
			Grounded = floor.Hit && !floor.StartedSolid && floor.Normal.z > .5f && WorldRotation.Up.z > .35f &&
				groundGap > -12f && (groundGap < 6f ||
					(!GearUp && GearBridge.IsValid() && GearBridge.WheelSupported));
			if ( Grounded ) Altitude = 0f;
			Velocity = Body.Velocity;
		}
		// A press during rotation may precede the next ground telemetry sample.
		if ( (float)_gearRequest > 0f && !GearUp && pilot.IsValid() && CanToggleGear )
		{
			_gearRequest = 0f;
			GearUp = true;
		}
		if ( automated && _computer.Flying( this ) ) _computer.Fly( this, dt );
		else if ( !parked ) AircraftFlightPhysics.Step( this, dt );
		// Fire, leaks, wreck transitions and pending volleys continue even while parked.
		Abilities.Tick( ConsumeTriggerForAbilityTick(), dt );
	}

	public override Transform CalculateEyeTransform( PlayerController player ) => _camera is null ? base.CalculateEyeTransform( player ) : _camera.Calculate( this, player, Time.Delta );

	public bool ContainsRider( PlayerController pc )
	{
		if ( !pc.IsValid() ) return false;
		if ( FindPilot() == pc ) return true;
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>() )
			if ( seat.Rider() == pc ) return true;
		return false;
	}

	public bool IsOccupant( Player player )
	{
		if ( !player.IsValid() ) return false;
		var pilot = FindPilot();
		if ( pilot.IsValid() && pilot.GetComponent<Player>() == player ) return true;
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>( true ) )
			if ( seat.Rider()?.GetComponent<Player>() == player ) return true;
		return false;
	}

	// The aircraft has no headlights; occupants must not toggle their personal flashlight while seated.
	void Global.IPlayerEvents.OnPlayerFlashlight( PlayerFlashlightEvent e )
	{
		if ( IsOccupant( e.Player ) ) e.Cancelled = true;
	}

	protected override void OnDisabled()
	{
		_modeAudio?.Stop( .04f ); _modeAudio = null;
		_hoverAudioObserved = false;
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		// AircraftSeatSafety recovers owner-local locomotion in the earlier parent callback.
		if ( Networking.IsHost )
		{
			foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>( true ) )
			{
				var passenger = seat.GetOccupant();
				if ( passenger.IsValid() ) using ( Rpc.FilterInclude( passenger.Network.Owner ) ) seat.Eject( passenger );
			}
			EjectPilot( FindPilot() );
		}
		ChangeLocalPilot( null );
		base.OnDestroy();
	}
}
