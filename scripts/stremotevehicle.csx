using Sandbox;
using Sandbox.UI;

// Manual camera link. The operator stays in the scene with normal collision and damage.
[Title( "ST Remote aircraft" ), Icon( "settings_remote" )]
public class StRemoteVehicle : Component, Component.IPressable, Local.IPlayerEvents, IPhysgunEvent
{
	[Property] public string MotorSound { get; set; }
	[Property] public int Kind { get; set; }
	[Property] public string Callsign { get; set; }
	[Property] public float Clearance { get; set; }
	[Property] public GameObject Airframe { get; set; }
	[Property] public GameObject[] Rotors { get; set; }
	[Property] public GameObject[] Stores { get; set; }
	[Sync( SyncFlags.FromHost )] public GameObject Pilot { get; set; }
	[Sync( SyncFlags.FromHost )] public float Battery { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public int Remaining { get; set; }
	[Sync( SyncFlags.FromHost )] public float Integrity { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public bool Armed { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float BlockedUntil { get; set; }
	[Sync( SyncFlags.FromHost )] public float Elevation { get; set; }
	private bool Wing => Kind >= 4;
	private bool Impact => Kind == 0 || Kind == 4;
	[Property] public float SpeedLimit { get; set; }
	private float Limit => SpeedLimit > 0 ? MathX.Clamp( SpeedLimit, 100f, 2800f ) : Kind switch { 0 => 1020f, 1 => 750f, 2 => 660f, 3 => 560f, 4 => 1380f, _ => 930f };
	// Scout and smoke roles have more station time. Heavy payloads give up agility.
	[Property] public float BatterySeconds { get; set; }
	private float Endurance => BatterySeconds > 0 ? MathX.Clamp( BatterySeconds, 10f, 600f ) : Kind switch { 0 => 48f, 1 => 91f, 2 => 123f, 3 => 82f, 4 => 56f, _ => 102f };
	[Property] public float Durability { get; set; }
	private float Strength => Durability > 0 ? MathX.Clamp( Durability, 1f, 1000f ) : Kind switch { 0 => 26f, 1 => 41f, 2 => 52f, 3 => 72f, 4 => 36f, _ => 56f };
	[Property] public float SignalRange { get; set; }
	private float Range => SignalRange > 0 ? MathX.Clamp( SignalRange, 500f, 24000f ) : Kind < 3 ? 6100f : 9500f;
	private Rigidbody _body;
	private Prop _prop;
	private bool _linked, _broken;
	private Vector3 _stick;
	private float _heading, _target, _tilt, _bank, _throttle;
	private TimeSince _heard, _age;
	private TimeUntil _sample;
	private SoundHandle _motor;
	private float _rpm, _spin, _motorLoad;
	private bool _sport, _boost, _brake;
	private float _turnSpeed, _attitude, _lens, _launch;
	private Vector3 _command;
	private float Response( float halfLife ) => 1f - MathX.ExponentialDecay( 1f, 0f, halfLife, Time.Delta );
	private static float Wrap( float angle ) => ((angle % 360f + 540f) % 360f) - 180f;
	private float Cycle => Kind switch { 0 => .45f, 1 => 1.04f, 2 => 1.26f, 3 => 2.42f, 4 => .68f, _ => 1.58f };
	private float FloorLimit => Kind == 3 ? 34f : 24f;

	public void OnPhysgunGrab( IPhysgunEvent.GrabEvent e )
	{
		// A parked drone can still be placed or recovered with the physgun.
		if ( _linked || Pilot.IsValid() ) e.Cancelled = true;
	}

	protected override void OnStart()
	{
		_body = GetComponent<Rigidbody>();
		_prop = GetComponent<Prop>();
		if ( !Networking.IsHost ) return;
		if ( Pilot.IsValid() ) Release();
		Remaining = Stores?.Length ?? 0;
		if ( _prop.IsValid() ) _prop.OnPropTakeDamage = OnHit;
	}

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
		=> new Component.IPressable.Tooltip( Pilot.IsValid() ? "Link occupied" : Battery <= 0 ? "Battery depleted" : $"Pilot {Callsign}", "videocam", null );
	public bool CanPress( Component.IPressable.Event e ) => !_broken && !Pilot.IsValid() && Battery > 0f;
	public bool Press( Component.IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return false;
		Connect( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	protected void Connect( GameObject source )
	{
		if ( !source.IsValid() || !_body.IsValid() || _linked || _broken || !Game.IsPlaying || Battery <= 0 || Player.IsHeld( GameObject ) ) return;
		var p = source.GetComponentInParent<Player>( true );
		if ( !p.IsValid() || !p.Controller.IsValid() || p.Health <= 0 || Rpc.Caller is null || p.Network.Owner != Rpc.Caller ||
			(p.WorldPosition - WorldPosition).Length > 145f || Player.IsHeld( p.GameObject ) ) return;
		foreach ( var chair in Scene.GetAllComponents<BaseChair>() )
			if ( chair.GetOccupant() == p.Controller ) return;
		foreach ( var drone in Scene.GetAllComponents<StRemoteVehicle>() )
			if ( drone.Pilot == p.GameObject ) return;
		var wall = Scene.Trace.Ray( p.Controller.EyeTransform.Position, WorldPosition )
			.IgnoreGameObjectHierarchy( p.GameObject ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( wall.Hit || wall.StartedSolid ) return;
		_heading = _target = WorldRotation.Angles().yaw;
		_tilt = _lens = Wing ? 0f : 7f;
		_turnSpeed = _bank = _attitude = _launch = 0f;
		_command = Vector3.Zero;
		_sport = _boost = _brake = false;
		_sample = 0;
		Elevation = 0f;
		_throttle = .61f;
		_stick = Vector3.Zero;
		_body.MotionEnabled = true;
		_body.Gravity = false;
		_linked = true;
		_age = 0;
		_heard = 0;
		Pilot = p.GameObject;
	}

	private bool Owner() => _linked && Pilot.IsValid() && Rpc.Caller is not null && Pilot.Network.Owner == Rpc.Caller;
	[Rpc.Host]
	protected void Disconnect() { if ( Owner() ) Release(); }
	private void Release()
	{
		_linked = false;
		Armed = false;
		Pilot = null;
		if ( _body.IsValid() ) _body.Gravity = true;
	}

	[Rpc.Host( NetFlags.Unreliable )]
	protected void Steer( Vector3 stick, float yaw, float pitch, bool sport, bool boost, bool brake )
	{
		if ( !Owner() || !float.IsFinite( stick.LengthSquared ) || !float.IsFinite( yaw ) || !float.IsFinite( pitch ) ) return;
		_stick = new Vector3( MathX.Clamp( stick.x,-1f,1f ), MathX.Clamp( stick.y,-1f,1f ), MathX.Clamp( stick.z,-1f,1f ) );
		_sport = sport; _boost = boost; _brake = brake;
		_target = StRemoteVehicle.Wrap( yaw );
		_tilt = MathX.Clamp( pitch, Wing ? -44f : -65f, Wing ? 62f : 85f );
		_heard = 0;
	}

	[Rpc.Host]
	protected void ActionButton()
	{
		if ( !Owner() || !Pilot.GetComponent<Player>().IsValid() || Pilot.GetComponent<Player>().Health <= 0f || _broken || _age < .48f || ReadyAt > Time.Now || _heard > .6f ) return;
		UsePayload();
	}

	// Kept separate from the caller validation so drops and contact mode share one cycle.
	private void UsePayload()
	{
		if ( !Networking.IsHost || _broken || ReadyAt > Time.Now || BlockedUntil > Time.Now ) return;
		if ( Impact )
		{
			Armed = !Armed;
			ReadyAt = Time.Now + Cycle;
			return;
		}
		if ( Remaining <= 0 || Stores is null || Remaining > Stores.Length || Elevation < FloorLimit ) return;
		using var scope = Scene.Push();
		var rack = Stores[Remaining - 1];
		if ( !rack.IsValid() ) return;
		var point = rack.WorldPosition;
		// Reject obstructed stations instead of spawning on the other side of a wall.
		var sweep = Scene.Trace.Ray( WorldPosition, point ).Radius( 1.45f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger","satellite_fx" ).Run();
		var clear = Scene.Trace.Ray( point, point + Vector3.Down * 4f ).Radius( 1.45f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger","satellite_fx" ).Run();
		if ( sweep.Hit || sweep.StartedSolid || clear.Hit || clear.StartedSolid )
		{
			BlockedUntil = Time.Now + .42f;
			return;
		}
		BlockedUntil = 0f;
		var obj = Sandbox.GameObject.Clone( "effects/st_remote_payload.prefab", new Transform( point ), null, false, "Remote drop" );
		if ( !obj.IsValid() ) return;
		var drop = obj.GetComponent<StRemotePayload>( true );
		if ( !drop.IsValid() ) { obj.Destroy(); return; }
		drop.StartDrop( Pilot, GameObject, Kind, _body.Velocity, rack );
		rack.Enabled = false;
		obj.Enabled = true;
		obj.NetworkSpawn( true, null );
		Remaining--;
		ReadyAt = Time.Now + Cycle;
	}

	private void OnHit( DamageInfo hit )
	{
		if ( _broken || !Networking.IsHost || !float.IsFinite( hit.Damage ) || hit.Damage <= 0f ) return;
		_prop.Health = 1000000000f;
		Integrity = MathX.Clamp( Integrity - hit.Damage / Strength, 0f, 1f );
		if ( Integrity <= 0f ) BreakApart( WorldPosition, false );
	}
	private void BreakApart( Vector3 point, bool impact, GameObject target = null )
	{
		if ( _broken ) return;
		_broken = true;
		var actor = Pilot;
		Release();
		if ( impact ) StRemotePayload.Burst( Scene, GameObject, actor, point, Kind, target );
		else AircraftEffects.Present( Scene, point, SatelliteFx.TracerImpact, .7f, 32f, Vector3.Up );
		GameObject.Destroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_linked || !_body.IsValid() ) return;
		var p = Pilot.IsValid() ? Pilot.GetComponent<Player>() : null;
		if ( !p.IsValid() || p.Health <= 0 || !p.Controller.IsValid() || !p.Controller.Enabled || _heard > 2.5f ||
			(p.WorldPosition - WorldPosition).Length > Range || Battery <= 0 || Player.IsHeld( GameObject ) )
		{ Release(); return; }
		Fly();
	}
	private void Fly()
	{
		float dt = Time.Delta;
		bool stale = _heard > .34f;
		bool slow = stale || _brake;
		var input = slow ? Vector3.Zero : _stick;
		var agility = Kind == 3 ? 1.35f : Kind == 0 ? .8f : 1f;
		_command += (input - _command) * Response( (slow ? .026f : _sport ? .042f : .07f) * agility );
		_lens += (_tilt - _lens) * Response( .067f );
		_launch += (1f - _launch) * Response( Wing ? .24f : .115f );

		// Ease the last few degrees of a turn and discard unserved input on signal loss.
		float rate = Wing ? (Kind == 4 ? 106f : 82f) : (Kind == 3 ? 141f : 222f);
		rate *= _sport ? 1.16f : .86f;
		float delta = stale ? 0f : StRemoteVehicle.Wrap( _target - _heading );
		float demand = MathX.Clamp( delta * (Wing ? 5.2f : 12f), -rate, rate );
		_turnSpeed += (demand - _turnSpeed) * Response( Wing ? .086f : .039f );
		float step = _turnSpeed * dt;
		if ( step * delta >= 0f && step * step > delta * delta ) { step = delta; _turnSpeed = 0f; }
		_heading = StRemoteVehicle.Wrap( _heading + step );
		var axis = Rotation.FromYaw( _heading );
		Vector3 wanted;
		float pitch, bank;
		float pace = _boost && !slow ? 1f : _sport ? .91f : .74f;
		if ( Wing )
		{
			_throttle = MathX.Clamp( _throttle + (slow ? -.87f : _command.x * .58f) * dt, .34f, 1f );
			float lift = MathX.Clamp( ((float)_age - .42f) / .77f, 0f, 1f );
			lift = lift * lift * (3f - 2f * lift);
			pitch = -19f + (MathX.Clamp( _lens - _command.z * 24f, -44f, 62f ) + 19f) * lift;
			bank = -_turnSpeed / rate * (_sport ? 44f : 29f);
			wanted = (axis * Rotation.FromPitch( pitch )).Forward * (Limit * (_boost && !slow ? 1f : _throttle) * _launch);
		}
		else
		{
			// Assist: independent lens and altitude. Sport: forward input follows the lens.
			var ahead = _sport ? (axis * Rotation.FromPitch( _lens )).Forward : axis.Forward;
			var travel = ahead * _command.x + axis.Left * _command.y + Vector3.Up * (_command.z * .72f);
			if ( travel.LengthSquared > 1f ) travel = travel.Normal;
			wanted = travel * (Limit * pace * _launch);
			float takeoff = MathX.Clamp( (.72f - (float)_age) / .35f, 0f, 1f );
			if ( takeoff > 0f && input.z >= 0f && wanted.z < 92f && !slow )
				wanted.z += (92f - wanted.z) * takeoff * _launch;
			pitch = _command.x * (_sport ? 19f : 10f) + (_sport ? _lens * .37f : 0f);
			bank = -_command.y * (_sport ? 25f : 13f) - _turnSpeed / rate * (_sport ? 15f : 6f);
		}
		float inertia = Wing ? .159f : slow ? .057f : _sport ? .145f : .096f;
		var velocity = _body.Velocity + (wanted - _body.Velocity) * Response( inertia * agility );
		_bank += (bank - _bank) * Response( Wing ? .154f : .096f );
		_attitude += (pitch - _attitude) * Response( Wing ? .116f : .078f );
		_body.AngularVelocity = Vector3.Zero;
		WorldRotation = axis * Rotation.FromPitch( _attitude ) * Rotation.FromRoll( _bank );
		_body.Velocity = velocity;
		Battery = MathX.Clamp( Battery - dt * (.69f + .46f * velocity.Length / Limit + (_boost && !slow ? .29f : 0f)) / Endurance, 0f, 1f );
		if ( _sample <= 0f )
		{
			var floor = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 16000f )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger","satellite_fx" ).Run();
			Elevation = floor.StartedSolid ? 0f : floor.Hit ? MathX.Clamp( floor.Distance - Clearance, 0f, 16000f ) : 16000f;
			_sample = .09f;
		}
		if ( !Impact || !Armed || velocity.Length < 45f ) return;
		var contact = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * dt + velocity.Normal * (Wing ? 15f : 8f) )
			.Radius( 3f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger","satellite_fx","sky" );
		if ( Pilot.IsValid() ) contact = contact.IgnoreGameObjectHierarchy( Pilot );
		var touch = contact.Run();
		if ( touch.Hit || touch.StartedSolid )
			BreakApart( touch.StartedSolid ? WorldPosition : touch.EndPosition + touch.Normal * 2f, true, touch.GameObject );
	}


	private Player _local;
	private bool _move, _look, _press, _released;
	private float _yaw, _pitch, _zoom, _lastTick = -1f;
	private TimeUntil _send, _refreshInput;
	private Vector3 _sentStick;
	private float _sentYaw, _sentPitch;
	private bool _sentFast, _sentBoost, _sentLock;
	private CameraComponent _filtered;
	private string _tag;
	private bool _addedView, _fast, _color, _held, _boosting, _locked;
	private float _viewPitch, _viewYaw, _viewRoll, _viewSpeed;
	private TimeSince _connected;
	private TimeUntil _noiseRetry;
	private SoundHandle _noise;
	private float _noiseVolume, _feedbackCycle;
	private int _lastStores;
	private bool _lastArmed;
	private TimeUntil _reject;
	private void ResetFilter()
	{
		if ( !_filtered.IsValid() ) return;
		if ( _addedView ) _filtered.RenderExcludeTags.Remove( "viewmodel" );
		if ( _tag is not null ) _filtered.RenderExcludeTags.Remove( _tag );
		_filtered = null;
	}
	private GameObject _display;
	private StRemoteHud _hud;
	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying || !_body.IsValid() ) return;
		var who = Pilot.IsValid() ? Pilot.GetComponent<Player>() : null;
		if ( _local is not null && (!_local.IsValid() || _local != who || _local.Health <= 0f) ) ClearView();
		if ( who.IsValid() && who.IsLocalPlayer && who.Health > 0 && who.Controller.IsValid() )
		{
			if ( _local != who )
			{
				_local = who;
				Holster( true );
				var pc = who.Controller;
				_move = pc.UseInputControls; _look = pc.UseLookControls; _press = pc.EnablePressing;
				pc.UseInputControls = pc.UseLookControls = pc.EnablePressing = false;
				pc.WishVelocity = Vector3.Zero;
				_released = false;
				_yaw = WorldRotation.Angles().yaw;
				_pitch = Wing ? 0f : 7f;
				_zoom = _viewRoll = _viewSpeed = 0f;
				_viewPitch = _pitch;
				_viewYaw = _yaw;
				_fast = _color = _locked = _boosting = false;
				_held = true;
				_connected = 0;
				_noiseRetry = 0;
				_lastStores = Remaining;
				_lastArmed = Armed;
				_feedbackCycle = ReadyAt;
				_reject = 0;
				_lastTick = -1f;
				_send = 0; _refreshInput = 0;
				_tag = $"stlink_{GameObject.Id:N}".Substring( 0, 31 );
				if ( Airframe.IsValid() )
					foreach ( var model in Airframe.GetComponentsInChildren<ModelRenderer>( true ) ) model.GameObject.Tags.Add( _tag );
				var system = Scene.Get<SatelliteMapSystem>()?.Cache.Remote;
				if ( system is not null ) system.Active = this;
			}
			Poll();
		}
		if ( !Impact && Stores is not null )
			for ( int i = 0; i < Stores.Length; i++ )
				if ( Stores[i].IsValid() && Stores[i].Enabled != (i < Remaining) ) Stores[i].Enabled = i < Remaining;
		float power = MathX.Clamp( _body.Velocity.Length / Limit, 0f, 1f );
		float climb = MathX.Clamp( _body.Velocity.z / Limit, -.28f, .52f );
		_motorLoad += (climb - _motorLoad) * MathX.Clamp( Time.Delta * 3.8f, 0f, 1f );
		_rpm += ((Pilot.IsValid() ? .57f + power * .43f : 0f) - _rpm) * MathX.Clamp( Time.Delta * 5f, 0f, 1f );
		if ( _rpm < .012f ) { StopMotor(); return; }
		if ( Rotors is not null )
		{
			_spin = (_spin + Time.Delta * _rpm * (Kind == 3 ? 1260f : 1820f)) % 360f;
			for ( int i = 0; i < Rotors.Length; i++ )
				if ( Rotors[i].IsValid() ) Rotors[i].LocalRotation = Rotation.FromYaw( i % 2 == 0 ? _spin : -_spin );
		}
		if ( _motor is null || !_motor.IsPlaying )
		{
			string id = Wing ? "wing" : Kind == 3 || Kind == 2 ? "lift" : "racer";
			_motor = Sound.Play( StAsset.Audio( MotorSound, $"sounds/st_remote/{id}.sound", "sounds/satellite_support/survey_motor.sound" ), WorldPosition, .09f );
		}
		if ( _motor is not null )
		{
			_motor.Position = WorldPosition;
			_motor.Volume = _rpm * (_local.IsValid() ? .26f : .62f) * (1f + .27f * _motorLoad);
			_motor.Pitch = .56f + _rpm * .49f + .14f * _motorLoad + (Kind == 0 || Kind == 2 || Kind == 4 ? .07f : -.03f);
		}
	}

	private BaseCombatWeapon _previousWeapon;
	private void Holster( bool entering )
	{
		var inventory = _local.GetComponent<PlayerInventory>();
		if ( !inventory.IsValid() ) return;
		if ( entering ) _previousWeapon = inventory.ActiveWeapon;
		// Sandbox ignores SwitchWeapon(null) outside its native seat mode.
		if ( inventory.ActiveWeapon.IsValid() ) inventory.ForceHolster();
	}
	internal void Poll()
	{
		if ( !_local.IsValid() || Pilot != _local.GameObject || _lastTick == Time.Now ) return;
		_lastTick = Time.Now;
		Holster( false );
		var pc = _local.Controller;
		if ( !pc.IsValid() ) return;
		bool active = !Mouse.Visible && !Input.Suppressed;
		string use = pc.UseButton;
		if ( !Input.Down( use ) ) _released = true;
		bool leave = Input.EscapePressed || (_released && active && Input.Pressed( use ));
		// A held mouse button on entry must never activate the payload.
		bool fire = active && !_held && Input.Pressed( "attack1" );
		_held = Input.Down( "attack1" );
		if ( active && Input.Keyboard.Pressed( "n" ) ) _color = !_color;
		if ( active && Input.Pressed( "reload" ) ) _fast = !_fast;
		_locked = !active || Input.Keyboard.Down( "x" );
		_boosting = !_locked && Input.Keyboard.Down( "shift" );
		bool optics = active && Input.Down( "attack2" );
		_zoom += ((optics ? 1f : 0f) - _zoom) * Response( Impact ? .076f : .118f );
		var stick = active ? Input.AnalogMove : Vector3.Zero;
		stick.z = !active ? 0f : (Input.Down( "jump" ) ? 1f : 0f) - (Input.Down( "duck" ) ? 1f : 0f);
		if ( active )
		{
			float sense = (_fast ? .133f : .109f) * (1f - (Impact ? .54f : .3f) * _zoom);
			var look = Input.UsingController ? new Vector2( Input.AnalogLook.yaw, Input.AnalogLook.pitch ) * (1f - _zoom * .5f) :
				new Vector2( -Input.MouseDelta.x, Input.MouseDelta.y ) * sense;
			_yaw += look.x;
			if ( Wing ) _yaw += stick.y * (_fast ? 84f : 63f) * Time.Delta;
			float heading = WorldRotation.Angles().yaw;
			float ahead = Wing ? 33f : _fast ? 48f : 31f;
			_yaw = StRemoteVehicle.Wrap( heading + MathX.Clamp( StRemoteVehicle.Wrap( _yaw - heading ), -ahead, ahead ) );
			if ( Impact || !optics ) _pitch = MathX.Clamp( _pitch + look.y, Wing ? -44f : -65f, Wing ? 62f : 85f );
		}
		Input.Clear( use ); Input.Clear( "attack1" ); Input.Clear( "attack2" );
		Input.Clear( "jump" ); Input.Clear( "duck" ); Input.Clear( "reload" );
		Input.MouseWheel = default;
		Input.Clear( "SlotNext" ); Input.Clear( "SlotPrev" );
		Input.AnalogMove = Vector3.Zero;
		if ( leave ) { Input.EscapePressed = false; Disconnect(); return; }
		if ( _send <= 0 || fire )
		{
			if ( fire || _refreshInput <= 0f || stick != _sentStick || _sentYaw != _yaw || _sentPitch != _pitch ||
				_sentFast != _fast || _sentBoost != _boosting || _sentLock != _locked )
			{
				Steer( stick, _yaw, _pitch, _fast, _boosting, _locked );
				_sentStick = stick; _sentYaw = _yaw; _sentPitch = _pitch;
				_sentFast = _fast; _sentBoost = _boosting; _sentLock = _locked;
				_refreshInput = .095f;
			}
			_send = .025f;
		}
		if ( fire )
		{
			if ( ReadyAt > Time.Now || _connected < .48f || BlockedUntil > Time.Now || (!Impact && (Remaining <= 0 || Elevation < FloorLimit)) )
			{
				if ( _reject <= 0f ) SatelliteSpatialAudio.PlayLocal( "ui_error", .22f );
				_reject = .27f;
			}
			else ActionButton();
		}
	}

	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera || !_local.IsValid() || Pilot != _local.GameObject || !_body.IsValid() ) return;
		if ( _filtered != camera )
		{
			ResetFilter();
			_addedView = !camera.RenderExcludeTags.Has( "viewmodel" );
			if ( _addedView ) camera.RenderExcludeTags.Add( "viewmodel" );
			camera.RenderExcludeTags.Add( _tag );
			_filtered = camera;
			if ( _display.IsValid() ) _display.GetComponent<ScreenPanel>().TargetCamera = camera;
		}
		RenderLink( camera );
	}

	private void RenderLink( CameraComponent camera )
	{
		var facing = WorldRotation.Angles();
		float ease = _zoom * _zoom * (3f - 2f * _zoom);
		float tilt = Wing ? facing.pitch : _pitch;
		if ( !Impact ) tilt += (89f - tilt) * ease;
		_viewPitch += (tilt - _viewPitch) * Response( .034f );
		_viewYaw = StRemoteVehicle.Wrap( _viewYaw + StRemoteVehicle.Wrap( facing.yaw - _viewYaw ) * Response( .021f ) );
		_viewRoll += (facing.roll * (_fast ? .78f : .32f) * (1f - ease) - _viewRoll) * Response( .044f );
		_viewSpeed += (MathX.Clamp( _body.Velocity.Length / Limit, 0f, 1f ) - _viewSpeed) * Response( .18f );
		camera.WorldPosition = WorldPosition;
		camera.WorldRotation = Rotation.FromYaw( _viewYaw ) * Rotation.FromPitch( _viewPitch ) * Rotation.FromRoll( _viewRoll );
		camera.FieldOfView = 87f + 6f * _viewSpeed * (1f - ease) - ease * (Impact ? 41f : 16f);
		if ( !_display.IsValid() )
		{
			_hud = null;
			_display = new GameObject( GameObject, true, "Remote optics" );
			_display.NetworkMode = NetworkMode.Never;
			_display.Flags |= GameObjectFlags.NotSaved;
			var panel = _display.Components.Create<ScreenPanel>();
			panel.ZIndex = 24;
			panel.TargetCamera = camera;
		}
		_hud ??= _display.GetComponent<ScreenPanel>().GetPanel()?.AddChild<StRemoteHud>();
		if ( !Pilot.IsValid() ) return;
		var home = Pilot.WorldPosition - WorldPosition;
		float dist = home.Length;
		float loss = MathX.Clamp( (dist / Range - .54f) * 2.17f + (1f - Integrity) * .44f, 0f, 1f );
		if ( (_noise is null || !_noise.IsPlaying) && _noiseRetry <= 0f )
		{
			_noiseRetry = .35f;
			_noise = SatelliteSpatialAudio.PlayLocal( StAsset.Audio( null, "sounds/st_remote/link_static.sound", "sounds/satellite_support/release01/radio_static.sound" ), .095f );
			if ( _noise is not null ) _noiseVolume = _noise.Volume;
		}
		if ( _noise is not null ) _noise.Volume = _noiseVolume * (1f + loss * 1.65f) * (_color ? .45f : 1f);
		// Local confirmation follows a replicated transition, never a speculative click.
		if ( _feedbackCycle != ReadyAt || _lastStores != Remaining || _lastArmed != Armed )
		{
			if ( _lastStores > Remaining )
				SatelliteSpatialAudio.PlayLocal( "sling_release", .34f, Kind == 3 ? .85f : 1.15f );
			else if ( _lastArmed != Armed )
				SatelliteSpatialAudio.PlayLocal( "ui_confirm", .24f, Armed ? 1.2f : .86f );
			_feedbackCycle = ReadyAt;
			_lastArmed = Armed;
			_lastStores = Remaining;
		}
		string role = Impact ? (Armed ? "ARMED" : "SAFE") : Kind == 2 ? "SMOKE" : Kind == 3 ? "HEAVY" : Kind == 5 ? "WING" : "LIGHT";
		float cooldown = MathX.Clamp( (ReadyAt - Time.Now) / Cycle, 0f, 1f );
		string status = _connected < .48f ? "LINKING" : cooldown > 0f ? "CYCLING" : Impact ? "CONTACT" :
			Remaining == 0 ? "EMPTY" : BlockedUntil > Time.Now ? "OBSTRUCTED" : Elevation < FloorLimit ? "TOO LOW" : "READY";
		var bearing = home.WithZ( 0 ).LengthSquared > 1f ? Rotation.LookAt( home.WithZ( 0 ) ).Angles().yaw : _viewYaw;
		string mode = _locked ? (Wing ? "IDLE" : "BRAKE") : _boosting ? "BOOST" : _fast ? "SPORT" : "ASSIST";
		_hud?.Refresh( Callsign, role, status, mode, Remaining, Battery, Integrity, dist / Range, dist, Elevation,
			_body.Velocity, new Vector3( _viewYaw, _viewPitch, _viewRoll ), StRemoteVehicle.Wrap( _viewYaw - bearing ), cooldown,
			(float)_connected, _zoom, Wing, Impact, _color );
	}

	private void StopMotor() { _motor?.Stop( .18f ); _motor = null; }
	private void ClearView()
	{
		_noise?.Stop( .13f );
		_noise = null;
		if ( _local is null && !_display.IsValid() && !_filtered.IsValid() ) return;
		var system = Scene.Get<SatelliteMapSystem>()?.Cache.Remote;
		if ( system is not null && system.Active == this ) system.Unlink();
		if ( _local.IsValid() && _local.Controller.IsValid() )
		{
			var pc = _local.Controller;
			pc.UseInputControls = _move; pc.UseLookControls = _look; pc.EnablePressing = _press;
			if ( _local.Health > 0f && _previousWeapon.IsValid() )
				_local.GetComponent<PlayerInventory>()?.SwitchWeapon( _previousWeapon, false );
		}
		_previousWeapon = null;
		ResetFilter();
		if ( Airframe.IsValid() && _tag is not null )
			foreach ( var model in Airframe.GetComponentsInChildren<ModelRenderer>( true ) ) model.GameObject.Tags.Remove( _tag );
		_tag = null;
		_filtered = null; _local = null;
		_display?.Destroy(); _display = null; _hud = null;
	}
	protected override void OnDisabled() { StopMotor(); ClearView(); if ( Networking.IsHost && _linked ) Release(); }
	protected override void OnDestroy() { StopMotor(); ClearView(); }
}

public sealed class StRemoteInput
{
	internal StRemoteVehicle Active;
	private bool _waitForRelease;
	internal void Unlink()
	{
		Active = null;
		_waitForRelease = true;
	}
	internal void Collect()
	{
		if ( Active.IsValid() ) { Active.Poll(); return; }
		if ( !_waitForRelease ) return;
		// A held payload button must not turn into a shot from the restored weapon.
		_waitForRelease = Input.Down( "attack1" ) || Input.Down( "attack2" );
		if ( _waitForRelease ) { Input.Clear( "attack1" ); Input.Clear( "attack2" ); }
	}
}

// Camera-local display. Owns no global effects or input bindings.
public sealed class StRemoteHud : Panel
{
	private Panel _grain, _sweep, _bars, _level, _fill, _home, _tone, _lens, _launch;
	private readonly Panel[] _cells = new Panel[6];
	private readonly Panel[] _signal = new Panel[5];
	private readonly Panel[] _ruler = new Panel[17];
	private readonly Label[] _numbers = new Label[17];
	private Label _id, _mode, _channel, _volts, _connection, _heading, _timer, _velocity, _alt, _vs, _distance, _health, _warning, _help, _role, _status, _quantity, _pitch;
	private TimeUntil _update;
	private int _frame;
	private static readonly Color Ink = new Color( .95f, .98f, 1f );
	private static readonly Color Warn = new Color( 1f, .64f, .32f );
	private Panel Tile( Panel parent, string css )
	{
		var p = parent.AddChild<Panel>();
		p.AddClass( css );
		return p;
	}
	private Panel Line( Panel parent, float x, float y, float w, float h )
	{
		var p = Tile( parent, "line" );
		p.Style.Left = x; p.Style.Top = y; p.Style.Width = w; p.Style.Height = h;
		return p;
	}
	private Panel Anchor( float x, float y )
	{
		var p = Tile( this, "anchor" );
		p.Style.Left = Length.Percent( x ); p.Style.Top = Length.Percent( y );
		return p;
	}
	private Label TextAt( Panel parent, float x, float y, float w, int size, string initial, TextAlign align = TextAlign.Left )
	{
		var l = parent.AddChild<Label>();
		l.AddClass( "tele" );
		l.Style.Left = x; l.Style.Top = y; l.Style.Width = w; l.Style.FontSize = size;
		l.Style.TextAlign = align;
		l.Text = initial;
		return l;
	}
	public StRemoteHud()
	{
		StyleSheet.Parse( @".st-link {
 position:absolute; top:0; left:0; width:100%; height:100%; overflow:hidden; pointer-events:none;
 font-family:Roboto Mono; font-weight:700; color:#f4faff; text-shadow:1px 1px 3px #050b10;
 .anchor,.tele,.line,.grain,.noiseband,.lens,.tone,.launch,.level {position:absolute;}
 .anchor,.level {width:0;height:0;overflow:visible;}
 .tele {white-space:nowrap;letter-spacing:1px;}
 .line {background-color:#f1f8ff;box-shadow:0px 1px 2px #0a1018;}
 .tone {width:100%;height:100%;backdrop-filter:saturate(0) contrast(1.13) brightness(1.04);}
 .lens {width:100%;height:100%;background-image:radial-gradient(rgba(0,0,0,0) 26%,rgba(0,0,0,.14) 53%,rgba(0,0,0,.69) 80%);}
 .grain {width:155%;height:180%;background-image:url(""/ui/recon/pila_grain.png"");background-repeat:repeat;background-size:192px 192px;}
 .noiseband {width:100%;height:9%;background-image:linear-gradient(transparent,rgba(244,248,255,.15),transparent);}
 .launch {width:100%;height:100%;background-color:#090d11;}
}", true );
		AddClass( "st-link" );
		_tone = Tile( this, "tone" );
		_lens = Tile( this, "lens" );
		_grain = Tile( this, "grain" );
		_sweep = Tile( this, "noiseband" );
		var a = Anchor( 7f, 9f );
		Line( a, 0, 0, 4, 43 );
		_id = TextAt( a, 16, -6, 300, 22, "" );
		_channel = TextAt( a, 16, 23, 300, 14, "" );
		var b = Anchor( 93f, 9f );
		_connection = TextAt( b, -235, -4, 155, 16, "", TextAlign.Right );
		_volts = TextAt( b, -235, 21, 155, 16, "", TextAlign.Right );
		for ( int i = 0; i < 5; i++ ) _signal[i] = Line( b, i*12-61, 13-3*i, 8, 5+3*i );
		for ( int i = 0; i < 6; i++ ) _cells[i] = Line( b, i*11-66, 27, 8, 12 );
		var compass = Anchor( 50f, 10f );
		_heading = TextAt( compass, -66,-24,132,20,"",TextAlign.Center );
		Line( compass,-1,6,2,12 );
		for ( int i = 0; i < 17; i++ )
		{
			_ruler[i] = Line( compass,0,21,2,6 );
			_numbers[i] = TextAt( compass,0,36,49,13,"",TextAlign.Center );
		}
		_home = Line( compass,0,14,7,7 );
		_home.Style.Set( "transform", "rotate(45deg)" );
		_home.Style.BackgroundColor = Color.White;
		var c = Anchor( 50f, 50f );
		_level = Tile( c, "level" );
		for ( int side = -1; side <= 1; side += 2 )
		{
			Line( c, side*20-7,-1,14,2 );
			Line( c, -1,side*14-3,2,6 );
			Line( _level,side*94-26,0,52,2 );
			Line( _level,side*68-1,-7,2,9 );
			Line( _level,side*142-8,0,16,2 );
			var tape = Anchor( side == -1 ? 17f : 83f, 50f );
			for ( int j=-5; j<=5; j++ )
			{
				int span = j == 0 ? 23 : j % 2 == 0 ? 12 : 6;
				Line( tape, side < 0 ? -span : 0, j*16, span, 2 ).Style.Opacity = j == 0 ? 1f : .65f;
			}
			var align = side < 0 ? TextAlign.Right : TextAlign.Left;
			float x = side < 0 ? -147f : 36f;
			var label = TextAt( tape,x,-21,112,30,"",align );
			TextAt( tape,x,18,112,14,side < 0 ? "KM/H" : "M AGL",align );
			if ( side < 0 ) _velocity = label; else _alt = label;
		}
		Line( c,-1,-1,3,3 );
		_pitch = TextAt( c,-96,52,192,13,"",TextAlign.Center );
		_warning = TextAt( Anchor(50f,24f),-194,0,388,19,"",TextAlign.Center );
		_warning.Style.FontColor = Warn;
		var load = Anchor( 50f, 77f );
		_role = TextAt( load,-142,-21,284,19,"",TextAlign.Center );
		_bars = Line( load,-76,8,152,3 );
		_bars.Style.Opacity = .32f;
		_fill = Line( load,-76,8,152,3 );
		_status = TextAt( load,-142,20,284,14,"",TextAlign.Center );
		var low = Anchor( 7f, 87f );
		_mode = TextAt( low,0,-29,264,20,"" );
		_timer = TextAt( low,0,1,264,15,"" );
		_health = TextAt( low,0,24,264,15,"" );
		var right = Anchor(93f,87f);
		_distance = TextAt( right,-265,-29,265,20,"",TextAlign.Right );
		_vs = TextAt( right,-265,1,265,15,"",TextAlign.Right );
		_quantity = TextAt( right,-265,24,265,15,"",TextAlign.Right );
		_help = TextAt( Anchor(50f,93f),-510,0,1020,14,"",TextAlign.Center );
		_launch = Tile( this, "launch" );
	}
	private static string Mark( int n ) => n switch
	{
		0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => $"{n:000}"
	};
	public void Refresh( string title, string role, string state, string mode, int count,
		float battery, float hp, float ratio, float range, float alt, Vector3 velocity, Vector3 angles,
		float home, float cooldown, float elapsed, float zoom, bool wing, bool impact, bool color )
	{
		float loss = MathX.Clamp( (ratio - .54f) * 2.17f + (1f - hp) * .44f, 0f, 1f );
		int tick = (int)(Time.Now * 23f);
		if ( tick != _frame )
		{
			_frame = tick;
			_grain.Style.Left = -(tick * 73 % 192);
			_grain.Style.Top = -(tick * 47 % 192);
			_grain.Style.Opacity = (color ? .034f : .083f) + .17f * loss;
			_sweep.Style.Top = Length.Percent( (tick % 103) * 1.08f - 10f );
			_sweep.Style.Opacity = .18f + .64f * loss;
		}
		_tone.Style.Display = color ? DisplayMode.None : DisplayMode.Flex;
		_launch.Style.Opacity = MathX.Clamp( 1f - elapsed * 4f, 0f, 1f );
		_fill.Style.Width = state == "EMPTY" ? 0f : 152f * (1f - cooldown);
		float bearing = (360f - angles.x) % 360f;
		float phase = bearing / 5f;
		int sector = (int)phase;
		for ( int i = 0; i < 17; i++ )
		{
			float pos = (i - 8 - phase + sector) * 23f;
			_ruler[i].Style.Left = pos - 1f;
			_numbers[i].Style.Left = pos - 24f;
			float fade = MathX.Clamp( (182f - (pos < 0f ? -pos : pos)) / 54f, 0f, 1f );
			_ruler[i].Style.Opacity = _numbers[i].Style.Opacity = fade;
		}
		_home.Style.Left = MathX.Clamp( home * 4.6f, -175, 175 ) - 3.5f;
		_level.Style.Top = MathX.Clamp( -angles.y * 1.51f, -105, 78 );
		if ( _update > 0 ) return;
		_update = .05f;
		_level.Style.Set( "transform", $"rotate({(int)-angles.z}deg)" );
		for ( int i = 0; i < 17; i++ )
		{
			int at = ((sector + i - 8 + 72) % 72) * 5;
			bool major = at % 15 == 0;
			_ruler[i].Style.Height = major ? 11 : 5;
			_numbers[i].Text = major ? Mark( at ) : "";
		}
		_heading.Text = $"{(int)(bearing + .5f) % 360:000} DEG";
		_id.Text = title.ToUpper();
		_channel.Text = color ? "LIVE   /   COLOR" : "LIVE   /   MONO";
		_volts.Text = $"BAT  {battery*100:0}%";
		_connection.Text = $"LINK  {MathX.Clamp(1f-ratio,0f,1f)*100:0}%";
		for ( int i = 0; i < 5; i++ ) _signal[i].Style.Opacity = (1f - ratio)*5 > i ? 1f : .24f;
		for ( int i = 0; i < 6; i++ ) _cells[i].Style.Opacity = battery*6 > i ? 1f : .24f;
		_velocity.Text = $"{velocity.Length * .09144f:0}";
		_alt.Text = alt >= 15990f ? "---" : $"{alt*.0254f:0}";
		_pitch.Text = zoom > .95f ? (impact ? "OPTICAL" : "DOWN CAM") : $"TILT  {(int)-angles.y} DEG";
		_mode.Text = mode;
		_timer.Text = $"T+  {(int)elapsed/60:00}:{(int)elapsed%60:00}";
		_health.Text = $"FRAME  {hp*100:0}%";
		_distance.Text = $"HOME  {range*.0254f:0} M";
		_vs.Text = $"V/S  {velocity.z*.0254f:0.0} M/S";
		_quantity.Text = wing ? "FIXED WING" : "MULTIROTOR";
		_role.Text = impact ? role : $"{role}   /   {count:00}";
		_role.Style.FontColor = role == "ARMED" ? Warn : Ink;
		_status.Text = state;
		_fill.Style.BackgroundColor = state == "EMPTY" || state == "TOO LOW" || state == "OBSTRUCTED" ? Warn : Ink;
		_warning.Text = ratio > .87f ? "WEAK LINK" : battery < .16f ? "LOW BATTERY" : hp < .30f ? "FRAME DAMAGE" : "";
		var keys = wing ? "W/S POWER   A/D TURN" : "WASD MOVE";
		var action = impact ? "LMB ARM   RMB ZOOM" : "LMB DROP   RMB DOWN";
		var brake = wing ? "X IDLE" : "X BRAKE";
		_help.Text = elapsed < 7f ? $"{keys}   |   SPACE/CTRL ALT   |   {action}   |   E EXIT" : $"R MODE   |   N VIDEO   |   SHIFT BOOST   |   {brake}   |   E EXIT";
		float width = Box.Rect.Width * ScaleFromScreen;
		if ( width > 0f && width < 1040f ) _help.Text = "R MODE   |   N VIDEO   |   E EXIT";
		_help.Style.Opacity = elapsed < 12f ? .96f : .65f;
	}
}


public class StRemotePayload : Component
{
	private GameObject _pilot, _carrier;
	private int _type;
	private Vector3 _velocity;
	private TimeSince _age;
	internal void StartDrop( GameObject actor, GameObject carrier, int type, Vector3 velocity, GameObject station )
	{
		_pilot = actor;
		_carrier = carrier;
		_velocity = velocity + Vector3.Down * 21f;
		_type = type;
		_age = 0;
		WorldTransform = station.WorldTransform;
		var source = station.GetComponent<ModelRenderer>( true );
		var mesh = GetComponent<ModelRenderer>( true );
		if ( source.IsValid() && mesh.IsValid() ) mesh.Model = source.Model;
	}
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age > 10f ) { GameObject.Destroy(); return; }
		float dt = Time.Delta;
		var next = WorldPosition + _velocity * dt + Scene.PhysicsWorld.Gravity * (.5f * dt * dt);
		_velocity += Scene.PhysicsWorld.Gravity * dt;
		var sweep = Scene.Trace.Ray( WorldPosition, next ).Radius( 1.4f ).WithoutTags( "satellite_fx","trigger","sky" );
		if ( _carrier.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( _carrier );
		if ( _pilot.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( _pilot );
		var hit = sweep.Run();
		if ( hit.Hit || hit.StartedSolid )
		{
			Burst( Scene, GameObject, _pilot, hit.StartedSolid ? WorldPosition : hit.EndPosition + hit.Normal * 2f, _type, hit.GameObject );
			GameObject.Destroy();
			return;
		}
		if ( _velocity.LengthSquared > 1f )
		{
			var flat = _velocity.WithZ( 0 );
			float yaw = flat.LengthSquared > 4f ? Rotation.LookAt( flat ).Angles().yaw : WorldRotation.Angles().yaw;
			float pitch = flat.LengthSquared > 4f ? Rotation.LookAt( _velocity.Normal ).Angles().pitch : _velocity.z < 0f ? 90f : -90f;
			var desired = Rotation.FromYaw( yaw ) * Rotation.FromPitch( pitch );
			WorldRotation = Rotation.Slerp( WorldRotation, desired, 1f - MathX.ExponentialDecay( 1f, 0f, .106f, dt ) );
		}
		WorldPosition = next;
	}
	internal static void Burst( Scene scene, GameObject origin, GameObject actor, Vector3 point, int type, GameObject target )
	{
		if ( !Networking.IsHost ) return;
		// Scale released payloads only. Contact drones retain their own blast profile.
		const float dropScale = 1.55f;
		if ( type == 2 )
		{
			AircraftEffects.Present( scene, point, SatelliteFx.ScreenSmoke, 12f, 230f * dropScale );
			return;
		}
		float radius = type switch { 0 => 174f, 3 => 184f, 4 => 220f, 5 => 148f, _ => 121f };
		if ( type == 1 || type == 3 || type == 5 ) radius *= dropScale;
		float power = type switch { 0 => 168f, 3 => 144f, 4 => 202f, 5 => 110f, _ => 92f };
		var payload = type switch { 0 => "st_dart", 3 => "st_atlas", 4 => "st_swift", 5 => "st_tern", _ => "st_kite" };
		var hull = SatelliteStrikeSystem.MountVehicleHit( target, point, point, actor, origin, type == 1 || type == 5 ? 4 : 3, payload );
		bool impact = type == 0 || type == 4;
		AircraftEffects.Present( scene, point, SatelliteFx.RocketImpact, impact ? 6.4f : 4.6f, radius * (impact ? 1.12f : .76f),
			audioOverride: "rocket_report", ignoreHull: origin );
		var damage = new DamageInfo( power, actor.IsValid() ? actor : origin, origin ) { Position = point, Origin = point };
		damage.Tags.Add( "explosion" );
		damage.Tags.Add( "st_drone_splash" );
		RadiusDamage.ApplyDamage( new Sphere( point, radius ), damage, impact ? .64f : .32f, hull ?? origin, true );
	}
}
