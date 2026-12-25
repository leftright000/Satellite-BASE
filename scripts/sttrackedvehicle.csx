using Sandbox.UI;
using Sandbox;

[Title( "ST Tracked Armor" ), Icon( "shield" )]
public class StTrackedVehicle : BaseChair, Local.IPlayerEvents, Component.IPressable
{
	[Property] public GameObject Traverse { get; set; }
	[Property] public GameObject Cradle { get; set; }
	[Property] public GameObject Barrel { get; set; }
	[Property] public Vector3 Muzzle { get; set; }
	[Property] public GameObject[] Wheels { get; set; }
	[Property] public float[] Radii { get; set; }
	[Property] public GameObject Belts { get; set; }
	[Property] public Model BurnedHull { get; set; }
	[Property] public Model TurretBase { get; set; }
	[Property] public Model Shoe { get; set; }
	[Property] public Vector3[] Route { get; set; }
	[Property] public float PitchLength { get; set; }
	[Property] public float Gauge { get; set; }
	[Property] public float RoadSpeed { get; set; }
	[Property] public float Rpm { get; set; }
	[Property] public int Caliber { get; set; }
	// Legacy prefabs default to 0 and keep the original four-position selector.
	[Property] public int WeaponSet { get; set; }
	private const int Abrams = 1, T90 = 2, Leopard = 3;
	private bool Modern => WeaponSet >= Abrams && WeaponSet <= Leopard;
	private bool Guided => WeaponSet == T90 && _inBore == 4;
	private float SelectedSpeed => !Modern ? ShellSpeed : Shell == 2 ? ShellSpeed * 1.24f :
		Shell == 4 && WeaponSet == T90 ? 146f : ShellSpeed;
	[Property] public string MotorSound { get; set; }
	[Property] public string TrackSound { get; set; }
	[Property] public string ShotSound { get; set; }
	[Property] public string TraverseSound { get; set; }
	[Property] public Model FragmentModel { get; set; }
	private string _driveAudio, _linksAudio, _traverseAudio, _shotAudio;
	private string ReportSound => _shotAudio ??= StAsset.Audio( ShotSound, DefaultReport, "sounds/satellite_support/mount_field.sound" );
	private string DefaultReport => WeaponSet switch
	{
		Abrams => "sounds/st_armor/m256.sound",
		T90 => "sounds/st_armor/a46.sound",
		Leopard => "sounds/st_armor/l55.sound",
		_ => "sounds/st_armor/gun" + Caliber + ".sound"
	};
	[Property] public float ShellSpeed { get; set; }
	[Property] public float Integrity { get; set; }
	[Property] public float Slew { get; set; }
	[Property] public float Depression { get; set; }
	[Property] public float Elevation { get; set; }
	[Property] public float Steering { get; set; }
	[Property] public float Arc { get; set; }
	[Sync( SyncFlags.FromHost )] public float Hull { get; set; }
	[Sync( SyncFlags.FromHost )] public float Heading { get; set; }
	[Sync( SyncFlags.FromHost )] public float Lift { get; set; }
	[Sync( SyncFlags.FromHost )] public float FiredAt { get; set; } = -100f;
	[Sync( SyncFlags.FromHost )] public float ChangedAt { get; set; } = -100f;
	private float LoadingAge => ChangedAt > FiredAt ? Time.Now - ChangedAt : Age;
	[Sync( SyncFlags.FromHost )] public int Shell { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 BurnCenter { get; set; }
	[Sync( SyncFlags.FromHost )] public float IgnitedAt { get; set; } = -100f;
	private int _inBore;
	private StTrackedVehicle _burnTarget;
	private GameObject _igniter;
	private TimeUntil _nextShell, _burnTick;
	// The native root chair also sees descendants seated at other stations.
	private PlayerController OccupantAt( BaseChair chair )
	{
		if ( !chair.IsValid() || !chair.SeatPosition.IsValid() ) return null;
		foreach ( var pc in chair.SeatPosition.GetComponentsInChildren<PlayerController>( true ) )
			if ( pc.GameObject.Parent == chair.SeatPosition ) return pc;
		return null;
	}
	private Player Driver => OccupantAt( this )?.GetComponent<Player>();
	public bool IsOpponent => GameObject.Tags.Has( "st_opponent" );
	private SatelliteOpponent _contact;
	private TimeUntil _plan, _reverse, _detour, _aimIn;
	private float _side, _bias, _rise;
	private bool _sighted;
	private Rigidbody _body;
	private Player _last, _local;
	[Sync( SyncFlags.FromHost )] public float DestroyedAt { get; set; } = -1f;
	private float _motor = 1f, _ring = 1f, _port = 1f, _starboard = 1f;
	private float _pitchRate, _previousHull, _nose;
	private float _yaw, _pitch, _wantYaw, _wantPitch, _zoom, _drive, _turn, _spin, _traverseRate;
	private bool _brake, _fire, _wreck;
	private SatelliteCrewGun _electrics;
	private bool Jammed => _electrics.IsValid() && Time.Now < _electrics.JammedUntil;
	private TimeSince _heard;
	private TimeUntil _send, _refreshInput;
	private Vector3 _sentStick;
	private float _sentYaw, _sentPitch;
	private float Cycle => 60f / Rpm;
	private float Age => Time.Now - FiredAt;
	private static float Limit( float v, float range ) => MathX.Clamp( v, -range, range );
	private static float Delta( float a ) => ((a % 360f + 540f) % 360f) - 180f;
	private float Bound( float a ) => Arc >= 180f ? StTrackedVehicle.Delta( a ) : StTrackedVehicle.Limit( a, Arc );
	private float Kmh => Vector3.Dot( _body.Velocity, WorldRotation.Forward ) * .09144f;
	private float Kick => StTrackedVehicle.Ramp( Age / .047f ) * StTrackedVehicle.Ramp( (.64f - Age) / .593f );
	private Vector3 Bore => Cradle.WorldPosition + Cradle.WorldRotation * Muzzle;
	private float SightBlend => MathX.Clamp( _zoom, 0f, 1f );

	protected override void OnStart()
	{
		if ( !GameObject.IsValid() ) return;
		base.OnStart();
		if ( !GameObject.IsValid() ) return;
		// The roof station already carries the synchronized EMP timer from the base.
		// A legacy tank with no station continues to work independently.
		_electrics = GetComponentInChildren<SatelliteCrewGun>( true );
		BindHull();
	}

	// Spawn and immediate removal can overlap component startup. Do not expose a
	// partially bound vehicle to the physics, camera or running gear updates.
	private bool BindHull()
	{
		if ( _body.IsValid() && _centers is not null ) return true;
		if ( !GameObject.IsValid() || _wreck ) return false;
		var prop = GetComponent<Prop>( true );
		var body = GetComponent<Rigidbody>( true );
		if ( !prop.IsValid() || !body.IsValid() || !Traverse.IsValid() || !Cradle.IsValid() || !Barrel.IsValid() ||
			Wheels is null || Radii is null || Wheels.Length != Radii.Length ) return false;
		for ( int i = 0; i < Wheels.Length; ++i ) if ( !Wheels[i].IsValid() ) return false;
		if ( _centers is null )
		{
			_centers = new Vector3[Wheels.Length];
			_angles = new float[Wheels.Length];
			for ( int i = 0; i < Wheels.Length; ++i ) _centers[i] = Wheels[i].LocalPosition;
			if ( Networking.IsHost && DestroyedAt < 0f ) Hull = Integrity;
			foreach ( var box in GetComponents<BoxCollider>() )
				if ( box.Scale.x * .5f > _nose ) _nose = box.Scale.x * .5f;
		}
		prop.OnPropTakeDamage = OnDamage;
		if ( _shoe <= 0f )
		{
			float belly = 0f;
			foreach ( var box in GetComponents<BoxCollider>() )
			{
				var depth = box.Scale.z * .5f - box.Center.z;
				if ( StTrackedVehicle.Abs( box.Center.y ) < Gauge * .5f ) { if ( depth > belly ) belly = depth; }
				else if ( depth > _sole ) { _sole = depth; _shoe = box.Scale.x * .5f; }
			}
			if ( _shoe <= 0f ) { _shoe = _nose * .76f; _sole = 36f; }
			_clearance = MathX.Clamp( _sole - belly, 1f, 34f );
		}
		_body = body;
		return true;
	}
	public override bool CanEnter( PlayerController player ) => !IsOpponent && player.IsValid() && _body.IsValid() && DestroyedAt < 0f && !_wreck &&
		(player.WorldPosition - WorldPosition).Length < 255f && SeatPosition.IsValid() && SeatPosition.Enabled && !OccupantAt( this ).IsValid() &&
		player.GetComponent<Player>() is { Health: > 0 } && !Player.IsHeld( player.GameObject );
	public override bool CanLeave( PlayerController player ) => player.IsValid() && OccupantAt( this ) == player;

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) return;
		UpdateBurn();
		if ( DestroyedAt >= 0f ) { UpdateWreck(); return; }
		if ( !BindHull() ) return;
		var user = Driver;
		if ( !IsOpponent ) CheckMountUse();
		if ( _local is not null && ( !_local.IsValid() || user != _local ) ) RestoreView();
		if ( user.IsValid() && user.IsLocalPlayer )
		{
			if ( _local != user ) { _local = user; _yaw = Heading; _pitch = Lift; _send = 0; _refreshInput = 0; _previousHull = WorldRotation.Angles().yaw; }
			var azimuth = WorldRotation.Angles().yaw;
			if ( Arc >= 180f ) _yaw = Bound( _yaw - StTrackedVehicle.Delta( azimuth - _previousHull ) );
			_previousHull = azimuth;
			var active = !Mouse.Visible && !Input.Suppressed;
			_zoom += ((active && Input.Down( "attack2" ) ? 1f : 0f) - _zoom) * (1f - MathX.ExponentialDecay( 1f, 0f, .09f, Time.Delta ));
			if ( active )
			{
				var normal = AircraftPreferences.Get( 28 );
				var scoped = AircraftPreferences.Get( 29 );
				var gain = .14f * ((1f - _zoom) * normal + .24f * _zoom * scoped);
				var key = AircraftPreferences.ShellKey();
				if ( Input.Keyboard.Pressed( key ) )
				{
					if ( key == "F" || key == "f" ) Input.Clear( "flashlight" );
					CycleShell();
				}
				var slot = AircraftPassengerSeat.NumberKey();
				if ( slot == 2 || slot == 3 ) SelectStation( 1, slot );
				_yaw = Bound( _yaw - Input.MouseDelta.x * gain );
				_pitch = MathX.Clamp( _pitch - Input.MouseDelta.y * gain, -Depression, Elevation );
			}
			if ( active && Input.Pressed( "attack1" ) ) RequestShot();
			if ( _send <= 0f )
			{
				var move = active ? Input.AnalogMove : Vector3.Zero;
				var throttle = Input.Down( "forward" ) ? 1f : Input.Down( "backward" ) ? -1f : move.x;
				var steer = Input.Down( "left" ) ? 1f : Input.Down( "right" ) ? -1f : move.y;
				var next = new Vector3( active ? throttle : 0f, active ? steer : 0f, active && Input.Down( "jump" ) ? 1f : 0f );
				if ( _refreshInput <= 0f || next != _sentStick || _sentYaw != _yaw || _sentPitch != _pitch || (active && Input.Pressed( "attack1" )) )
				{
					Command( _yaw, _pitch, next.x, next.y, next.z > 0 );
					_refreshInput = .095f;
					_sentStick = next; _sentYaw = _yaw; _sentPitch = _pitch;
				}
				_send = .025f;
			}
		}
		Pose();
		RunningGear();
		Audio( user.IsValid() || IsOpponent );
		Wake();
	}
	private bool Authorized() => Driver.IsValid() && Driver.Health > 0 && Rpc.Caller is not null && Driver.Network.Owner == Rpc.Caller;
	[Rpc.Host] protected void CycleShell()
	{
		if ( !Authorized() || _wreck || _nextShell > 0f ) return;
		Shell = (Shell + 1) % (Modern ? 5 : 4);
		ChangedAt = Time.Now;
		_fire = false;
		_nextShell = .16f;
	}
	[Rpc.Host] protected void RequestShot()
	{
		if ( !_wreck && !Jammed && Authorized() && LoadingAge >= Cycle ) _fire = true;
	}
	[Rpc.Host( NetFlags.Unreliable )]
	protected void Command( float yaw, float elevation, float drive, float turn, bool brake )
	{
		if ( _wreck || !Authorized() || !float.IsFinite( yaw ) || !float.IsFinite( elevation ) || !float.IsFinite( drive ) || !float.IsFinite( turn ) ) return;
		_wantYaw = Bound( yaw );
		_wantPitch = MathX.Clamp( elevation, -Depression, Elevation );
		_drive = StTrackedVehicle.Limit( drive, 1f ); _turn = StTrackedVehicle.Limit( turn, 1f ); _brake = brake; _heard = 0;
	}
	private void Pose()
	{
		Traverse.LocalRotation = Rotation.FromYaw( Heading );
		Cradle.LocalRotation = Rotation.FromPitch( -Lift );
		// Barrel is the renderer only. Keep the cradle axis unchanged for
		// the trajectory, rangefinder and second-seat sight.
		float age = Age;
		bool heavy = Caliber == 152;
		float ring = StTrackedVehicle.BarrelVibration( age, heavy ? 5.2f : 7.1f, .51f );
		float stop = StTrackedVehicle.BarrelVibration( age - .585f, 8.3f, .35f );
		float twist = StTrackedVehicle.BarrelVibration( age - .019f, 10.1f, .31f );
		Barrel.LocalPosition = new Vector3( -Kick * (heavy ? 14f : 9f) + stop * .42f, 0, 0 );
		Barrel.LocalRotation = new Angles( (ring - .32f * stop) * (heavy ? -.38f : -.25f), twist * .091f, 0 ).ToRotation();
	}
	private static float BarrelVibration( float age, float hz, float duration )
	{
		if ( age <= 0f || age >= duration ) return 0f;
		float fade = 1f - age / duration;
		return Rotation.FromYaw( age * (360f * hz) ).Forward.y * fade * fade;
	}
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_body.IsValid() ) return;
		BurnDamage();
		if ( _wreck ) return;
		var user = Driver;
		if ( _last != user )
		{
			_last = user; _wantYaw = Heading; _wantPitch = Lift;
			_fire = false; _turn = _drive = _pitchRate = _traverseRate = 0f;
		}
		var dt = Time.Delta;
		var automated = IsOpponent && !user.IsValid();
		if ( automated ) ThinkOpponent();
		else if ( !user.IsValid() || user.Health <= 0 || _heard > .32f )
		{
			_fire = false; _turn = _drive = 0f; _brake = true;
		}
		if ( Jammed )
		{
			_fire = false;
			Guiding = false;
			_wantYaw = Heading;
			_wantPitch = Lift;
			_traverseRate = _pitchRate = 0f;
		}
		var yawError = Arc >= 180f ? StTrackedVehicle.Delta( _wantYaw - Heading ) : _wantYaw - Heading;
		var motor = .35f + .65f * _ring;
		Heading = Bound( Heading + Travel( yawError, Slew * .91f * motor, dt, true ) );
		Lift = MathX.Clamp( Lift + Travel( _wantPitch - Lift, (Modern ? 12f : 7.2f) * motor, dt, false ), -Depression, Elevation );
		Pose();
		Drive( dt );
		if ( _fire && LoadingAge >= Cycle && (user.IsValid() || automated) ) Fire( user );
		_fire = false;
		if ( _inFlight ) Advance( dt );
	}
	private bool Obstacle( Vector3 direction, float distance )
	{
		var origin = WorldPosition + Vector3.Up * 51f;
		var hit = Scene.Trace.Sphere( 44f, origin, origin + direction * distance )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "satellite_fx", "trigger" ).Run();
		if ( hit.Hit || hit.StartedSolid ) return true;
		var lip = origin + direction * (_nose + 80f);
		var floor = Scene.Trace.Ray( lip, lip + Vector3.Down * 181f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "satellite_fx", "trigger", "player" ).Run();
		return !floor.Hit || floor.Normal.z < .46f;
	}

	private void ThinkOpponent()
	{
		if ( _plan > 0f ) return;
		_plan = .1f;
		_contact ??= new SatelliteOpponent();
		_contact.Observe( GameObject, Cradle.WorldPosition, 13500f );
		_drive = _turn = 0f;
		_brake = true;
		if ( !_contact.Tracking || !_body.MotionEnabled || WorldRotation.Up.z < .45f )
		{
			_sighted = false;
			return;
		}
		var to = _contact.Point - Cradle.WorldPosition;
		var distance = to.Length;
		if ( distance < 1f ) return;
		var time = distance / (SelectedSpeed * 39.37f);
		var line = to + (_contact.Motion - _body.Velocity) * time - Gravity * (.5f * time * time);
		var local = Rotation.LookAt( WorldRotation.Inverse * line ).Angles();
		var yaw = StTrackedVehicle.Delta( local.yaw );
		var pitch = -StTrackedVehicle.Delta( local.pitch );
		if ( !_sighted )
		{
			_aimIn = Game.Random.Float( .65f, 1.15f );
			_bias = Game.Random.Float( -.85f, .85f );
			_rise = Game.Random.Float( -.32f, .24f );
		}
		_sighted = _contact.Visible;
		_wantYaw = Bound( yaw + _bias );
		_wantPitch = MathX.Clamp( pitch + _rise, -Depression, Elevation );
		var align = Arc < 180f ? 2f : 24f;
		if ( StTrackedVehicle.Abs( yaw ) > align || distance > 2350f || distance < 710f || !_contact.Visible )
		{
			_brake = false;
			_turn = StTrackedVehicle.Limit( yaw / 32f, 1f );
			if ( StTrackedVehicle.Abs( yaw ) < 61f )
				_drive = distance < 710f ? -.78f : distance > 2350f || !_contact.Visible ? .72f : 0f;
			var front = WorldRotation.Forward;
			if ( _drive > 0f && _detour <= 0f && Obstacle( front, _nose + 215f ) )
			{
				_side = Obstacle( WorldRotation.Left, 275f ) ? -1f : 1f;
				_reverse = 1.2f;
				_detour = 3.2f;
			}
			if ( _detour > 0f )
			{
				_turn = _side;
				_drive = _reverse > 0f ? -.8f : Obstacle( front, _nose + 125f ) ? 0f : .45f;
			}
			if ( _drive < 0f && Obstacle( -front, _nose + 120f ) ) _drive = 0f;
		}
		if ( !_contact.Engaged || _aimIn > 0f || LoadingAge < Cycle || _inFlight || _detour > 0f ||
			distance < 460f || StTrackedVehicle.Abs( StTrackedVehicle.Delta( Heading - yaw ) ) > 1.2f || StTrackedVehicle.Abs( Lift - pitch ) > .72f ||
			!_contact.CanFire( GameObject, Bore ) ) return;
		var clearance = Scene.Trace.Ray( Cradle.WorldPosition, Bore ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( clearance.Hit || clearance.StartedSolid ) return;
		_fire = true;
		_sighted = false;
	}

	private float Travel( float error, float speed, float dt, bool yaw )
	{
		float rate = yaw ? _traverseRate : _pitchRate;
		float goal = StTrackedVehicle.Limit( error * 4.3f, speed );
		rate += StTrackedVehicle.Limit( goal - rate, speed * 3.6f * dt );
		float step = rate * dt;
		if ( StTrackedVehicle.Abs( error ) < .012f || (step * error > 0f && StTrackedVehicle.Abs( step ) >= StTrackedVehicle.Abs( error )) ) { rate = 0f; step = error; }
		if ( yaw ) _traverseRate = rate; else _pitchRate = rate;
		return step;
	}

	// Probe the actual hull and track boxes. The long overhang can cross a kerb
	// before the front shoe touches it, especially when starting from rest.
	// Sandbox loading docks commonly use a 32-unit lip. Allow the contact
	// tolerance on top of it but reject full walls and unsupported surfaces.
	private const float StepLimit = 34f;
	private float _shoe, _sole, _clearance, _stepLevel, _stepRun, _stepGrade;
	private Vector3 _stepStart, _stepAxis;
	private bool _corner;
	private TimeUntil _trackContact, _stepWindow, _crest;
	private float StepRise( float x, float y )
	{
		var p = WorldPosition + WorldRotation * new Vector3( x, y, -_sole );
		var hit = Scene.Trace.Ray( p + Vector3.Up * (StepLimit + 5f), p - Vector3.Up * 2f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "vehicle", "st_armor" ).Run();
		if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .84f ) return 0f;
		if ( hit.GameObject.IsValid() )
		{
			var body = hit.GameObject.GetComponentInParent<Rigidbody>();
			if ( body.IsValid() && body.MotionEnabled ) return 0f;
		}
		float rise = hit.EndPosition.z - p.z;
		float level = hit.EndPosition.z + _sole - WorldPosition.z;
		if ( rise < .85f || rise > StepLimit + 2f || level < .65f || level > StepLimit ) return 0f;
		return level;
	}

	private void Climb( float dt, float speed )
	{
		if ( _brake || StTrackedVehicle.Abs( _drive ) < .1f || WorldRotation.Up.z < .94f || _body.Velocity.z > 142f )
		{
			_stepWindow = 0f;
			return;
		}
		float sign = _drive > 0 ? 1f : -1f;
		var axis = WorldRotation.Forward.WithZ( 0f ).Normal * sign;
		float lead = 7f + MathX.Clamp( speed * sign * .20f, 0f, 94f );
		float rise = 0f, second = 0f;
		float overhang = _nose - _shoe;
		bool nose = false;
		for ( int i = -1; i <= 1; i++ )
		{
			float y = Gauge * i;
			var lip = StepRise( sign * (_nose + lead), y );
			if ( lip < _clearance - 1f ) lip = StepRise( sign * (_nose + 2.5f), y );
			var sample = 0f;
			if ( lip >= _clearance - 1f && lip > 0f ) { sample = lip; nose = true; }
			if ( i != 0 )
			{
				float tread = StepRise( sign * (_shoe + lead), y );
				if ( tread <= 0f ) tread = StepRise( sign * (_shoe + 2f), y );
				if ( tread > sample ) sample = tread;
			}
			if ( sample > rise ) { second = rise; rise = sample; }
			else if ( sample > second ) second = sample;
		}
		float travelled = Vector3.Dot( WorldPosition - _stepStart, _stepAxis );
		if ( _stepWindow > 0f && (travelled > _stepRun || Vector3.Dot( _stepAxis, axis ) < .68f) ) _stepWindow = 0f;
		if ( rise > 0f && _body.Velocity.z > -122f && (_stepWindow <= 0f || WorldPosition.z + rise + 1.4f > _stepLevel + .8f) )
		{
			_corner = second <= 0f;
			_stepStart = WorldPosition;
			_stepAxis = axis;
			_stepRun = lead + (nose ? overhang : 0f) + (_corner ? Gauge + 10f : 10f);
			_stepLevel = WorldPosition.z + rise + 1.4f;
			_stepWindow = MathX.Clamp( .38f + _stepRun / (StTrackedVehicle.Abs( speed ) + 46f), .46f, 1.65f );
		}
		if ( _stepWindow <= 0f ) return;
		// Pivot around the trailing tread. Once the back reaches the same
		// surface it can rise too, without lifting both ends off the ground.
		var heel = WorldPosition - axis * (_shoe - 4f);
		var support = Scene.Trace.Ray( heel, heel - Vector3.Up * (_sole + StepLimit + 5f) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "vehicle", "st_armor" ).Run();
		if ( !support.Hit || support.StartedSolid || support.Normal.z < .55f ) { _stepWindow = 0f; return; }
		var rear = support.EndPosition.z + _sole;
		// With an oblique approach, the leading pad on one side rides the
		// lip before the other touches it. Shift weight as the hull advances.
		if ( _corner )
		{
			float edge = Vector3.Dot( WorldPosition - _stepStart, _stepAxis ) - _stepRun + Gauge + 10f;
			rear += MathX.Clamp( _stepLevel - rear, 0f, StepLimit ) * MathX.Clamp( edge / (1.45f * _shoe), 0f, .65f );
		}
		_stepGrade = sign * MathX.Clamp( (_stepLevel - rear) / (2f * _shoe), 0f, .18f );
		var gap = _stepLevel - WorldPosition.z - StTrackedVehicle.Abs( _stepGrade ) * _shoe;
		if ( gap < -6f || gap > StepLimit + 4f ) { _stepWindow = 0f; return; }
		var top = WorldPosition + WorldRotation.Up * 55f;
		var overhead = Scene.Trace.Ray( top, top + Vector3.Up * (MathX.Clamp( gap, 0f, StepLimit + 2f ) + 3f) ).Radius( 10f )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( overhead.Hit || overhead.StartedSolid ) { _stepWindow = 0f; return; }
		_crest = MathX.Clamp( 1.7f * _shoe / (StTrackedVehicle.Abs( speed ) + 35f), .25f, .85f );
		// Follow the ledge height until the leading tread is over it. Keep the
		// horizontal drive continuous when a square collision edge stops the hull.
		float target = MathX.Clamp( gap * 14f + dt * -Scene.PhysicsWorld.Gravity.z, -26f, _corner ? 70f : 84f );
		var v = _body.Velocity;
		float traction = MathX.Clamp( 90f * StTrackedVehicle.Abs( _drive ) - Vector3.Dot( v, axis ), 0f, dt * 146f );
		_body.Velocity = v.WithZ( v.z + StTrackedVehicle.Limit( target - v.z, dt * 2480f ) ) + axis * traction;
	}
	private bool Contact( float x, float y )
	{
		var p = WorldPosition + WorldRotation * new Vector3( x, y, 0f );
		var hit = Scene.Trace.Ray( p, p - WorldRotation.Up * (_sole + (_stepWindow > 0f ? StepLimit + 6f : 8f)) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx", "player" ).Run();
		return hit.Hit && !hit.StartedSolid && hit.Normal.z > .48f;
	}
	private void Drive( float dt )
	{
		if ( !_body.MotionEnabled || WorldRotation.Up.z < .45f || !IsOpponent && !Driver.IsValid() && _drive == 0f && _body.Velocity.Length < 1f ) return;
		bool left = Contact( 65, Gauge ) || Contact( -65, Gauge ) || Contact( _nose * .74f, Gauge );
		bool right = Contact( 65, -Gauge ) || Contact( -65, -Gauge ) || Contact( -_nose * .74f, -Gauge );
		if ( left || right ) _trackContact = .16f;
		if ( _trackContact <= 0f ) { _stepWindow = 0f; return; }
		var grounded = left || right;
		var rot = WorldRotation;
		var v = _body.Velocity;
		// Limit upward collision impulses during a step, not jumps off a ledge.
		if ( _stepWindow > 0f && v.z > 112f )
		{
			v = v.WithZ( 112f );
			_body.Velocity = v;
		}
		float f = Vector3.Dot( v, rot.Forward ), lateral = Vector3.Dot( v, rot.Left );
		var ratio = MathX.Clamp( StTrackedVehicle.Abs( Kmh ) / RoadSpeed, 0f, 1f );
		var torque = (Hull < Integrity * .3f ? .58f : 1f) * (.38f + .62f * _motor) * (.42f + .29f * (_port + _starboard));
		float reverse = WeaponSet == Leopard ? .43f : WeaponSet == Abrams ? .39f : WeaponSet == T90 ? .19f : .27f;
		var target = _brake ? 0f : RoadSpeed * torque * _drive * (_drive < 0f ? reverse : 1f) / .09144f;
		float accel = _brake ? 188f : _drive * f < 0f ? 130f : _drive == 0 ? 34f : 74f + RoadSpeed * .8f - 19f * ratio;
		if ( grounded )
		{
			var traction = left && right ? 1f : .58f;
			// While the tracks straddle a ledge the hull can pitch enough for gravity
			// to cancel the entire low-speed drive. Supply grade torque only uphill.
			var grade = !_brake && _drive * rot.Forward.z > 0f && (target - f) * _drive > 0f ?
				MathX.Clamp( -Scene.PhysicsWorld.Gravity.z * StTrackedVehicle.Abs( rot.Forward.z ), 0f, 245f ) * StTrackedVehicle.Abs( _drive ) : 0f;
			var push = StTrackedVehicle.Limit( target - f, (accel + grade) * dt * torque * traction );
			_body.Velocity = v + rot.Forward * push - rot.Left * StTrackedVehicle.Limit( lateral, 270f * dt * traction );
			Climb( dt, f );
		}
		var desired = _brake ? 0f : (_turn + (_starboard - _port) * _drive * .24f) * Steering * .0174533f * (1.45f - ratio * .8f) * torque;
		_spin += StTrackedVehicle.Limit( desired - _spin, dt * 1.15f );
		var av = _body.AngularVelocity;
		// Arrest impulsive roll when only one track catches a kerb.
		// Leave stable slope angles alone and never drive across a gap.
		var single = !left || !right || (_stepWindow > 0f && _corner);
		var roll = Vector3.Dot( rot.Forward, av );
		var pitch = Vector3.Dot( rot.Left, av );
		var bank = rot.Left.z;
		var correction = bank - StTrackedVehicle.Limit( bank, single ? .065f : .21f );
		var rollRate = StTrackedVehicle.Limit( roll * MathX.Clamp( 1f - dt * (single ? 12f : 5f), 0f, 1f ) - correction * 27f * dt, single ? .49f : .83f );
		var pitchRate = StTrackedVehicle.Limit( pitch * MathX.Clamp( 1f - dt * 4f, 0f, 1f ), .83f );
		// Arrest the roll into the next ledge while the track is unloaded.
		// Once the suspension settles, normal slope response resumes.
		if ( _stepWindow > 0f )
		{
			var settle = MathX.Clamp( dt * 13f, 0f, 1f );
			rollRate += (StTrackedVehicle.Limit( -bank * 4f, .52f ) - rollRate) * settle;
			pitchRate = StTrackedVehicle.Limit( (rot.Forward.z - _stepGrade) * 14f, _corner ? .56f : .76f );
		}
		else if ( _crest > 0f && grounded && rot.Forward.z * _stepGrade > 0f )
		{
			// Once the first pad is over the edge, let the rear follow it.
			// Prevent the square collider's edge from pitching the nose up again.
			var progress = Vector3.Dot( WorldPosition - _stepStart, _stepAxis ) - _stepRun;
			var grade = _stepGrade * MathX.Clamp( 1f - progress / (1.45f * _shoe), 0f, 1f );
			var settle = StTrackedVehicle.Limit( (rot.Forward.z - grade) * 7f, .48f );
			if ( (settle - pitchRate) * _stepGrade > 0f ) pitchRate = settle;
		}
		var yawRate = Vector3.Dot( av, rot.Up );
		if ( grounded )
		{
			var steering = _spin * (single ? .63f : 1f);
			// A corner impulse must not steer the tank away from the driver's line.
			if ( _stepWindow > 0f || _crest > 0f ) yawRate = steering + StTrackedVehicle.Limit( yawRate - steering, .12f );
			yawRate += StTrackedVehicle.Limit( steering - yawRate, dt * 3f );
		}
		_body.AngularVelocity = rot.Forward * rollRate + rot.Left * pitchRate + rot.Up * StTrackedVehicle.Limit( yawRate, 1.4f );
	}


	private Vector3[] _centers;
	private float[] _angles;
	private GameObject _links;
	private GameObject[] _pads;
	private float _left, _right;
	private TimeUntil _suspension;

	// Clockwise route viewed from the left. The contact patch travels aft.
	private void RunningGear()
	{
		float speed = Vector3.Dot( _body.Velocity, WorldRotation.Forward );
		float turn = Vector3.Dot( _body.AngularVelocity, WorldRotation.Up );
		var camera = Scene.Camera;
		var close = camera.IsValid() && (camera.WorldPosition - WorldPosition).LengthSquared < 1322500f;
		if ( !close && !_local.IsValid() )
		{
			if ( _links.IsValid() ) { _links.Enabled = false; Belts.Enabled = true; }
			return;
		}
		float left = (speed - turn * Gauge) * Time.Delta, right = (speed + turn * Gauge) * Time.Delta;
		bool moving = StTrackedVehicle.Abs( speed ) + StTrackedVehicle.Abs( turn ) * Gauge > .8f;
		if ( !_links.IsValid() )
		{
			if ( !moving || Shoe is null || Shoe.IsError ) return;
			_links = new GameObject( GameObject, false, "Track runs" );
			_links.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_pads = new GameObject[Route.Length * 2];
			for ( int i = 0; i < _pads.Length; ++i )
			{
				var go = new GameObject( _links, true, "Track shoe" );
				go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				go.Components.Create<ModelRenderer>().Model = Shoe;
				_pads[i] = go;
			}
		}
		else if ( _links.Enabled && !Belts.Enabled && !moving && _suspension > 0f ) return;
		_left = (_left + left / PitchLength) % 1f; _right = (_right + right / PitchLength) % 1f;
		for ( int i = 0; i < _pads.Length; ++i )
		{
			bool port = i < Route.Length;
			var phase = i + Route.Length + (port ? _left : _right);
			var j = (int)phase % Route.Length;
			var a = Route[j]; var b = Route[(j + 1) % Route.Length];
			var next = Route[(j + 2) % Route.Length];
			var forward = Vector3.Lerp( b - Route[(j + Route.Length - 1) % Route.Length], next - a, phase - (int)phase ).Normal;
			_pads[i].LocalPosition = Vector3.Lerp( a, b, phase - (int)phase ) + new Vector3( 0, port ? Gauge : -Gauge, 0 );
			_pads[i].LocalRotation = Rotation.LookAt( forward, new Vector3( -forward.z, 0, forward.x ) );
		}
		// Let the new renderers register before retiring the continuous track mesh.
		if ( !_links.Enabled ) _links.Enabled = true;
		else if ( Belts.Enabled ) Belts.Enabled = false;
		bool scan = _suspension <= 0f;
		for ( int i = 0; i < Wheels.Length; ++i )
		{
			var c = _centers[i];
			_angles[i] = (_angles[i] + (c.y > 0 ? left : right) * 57.29578f / Radii[i]) % 360f;
			Wheels[i].LocalRotation = Rotation.FromPitch( _angles[i] );
			if ( !scan || c.z - Radii[i] > -29f ) continue;
			var axle = WorldPosition + WorldRotation * c;
			var t = Scene.Trace.Ray( axle, axle - WorldRotation.Up * (Radii[i] + 8f) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx", "player" ).Run();
			var travel = t.Hit ? StTrackedVehicle.Limit( c.z + 36f - t.Distance, 3f ) : -2f;
			Wheels[i].LocalPosition = Vector3.Lerp( Wheels[i].LocalPosition, c + Vector3.Up * travel, .48f );
		}
		if ( scan ) _suspension = moving ? .047f : .32f;
	}
	private static float Abs( float v ) => v >= 0 ? v : -v;
	private SoundHandle _engine, _treads, _gears;
	private TimeUntil _gearHold, _gearRetry;
	private float _rpm, _oldHeading, _oldLift, _reported = -100f;
	private int _reload;
	private float _lastChange = -100f;
	private SoundHandle Layer( SoundHandle h, string path, float volume, float pitch )
	{
		if ( volume < .01f ) { h?.Stop( .18f ); return null; }
		if ( h is null || !h.IsPlaying ) h = Sound.Play( path, WorldPosition, .06f );
		if ( h is not null ) { h.Position = WorldPosition; h.Pitch = pitch; h.Volume = volume; }
		return h;
	}
	private void StopTraverse()
	{
		_gears?.Stop( .09f );
		_gears = null;
		_gearHold = 0f;
		_gearRetry = 0f;
	}

	private void TraverseAudio( bool occupied, float turn, float tilt )
	{
		if ( !occupied || !Scene.Camera.IsValid() || (Scene.Camera.WorldPosition - WorldPosition).LengthSquared > 810000f )
		{
			if ( _gears is not null || _gearHold > 0f ) StopTraverse();
			return;
		}
		// The turret steps in fixed time. One silent render frame is not a stop.
		var threshold = _gears is null ? .0015f : .00035f;
		if ( turn * turn + tilt * tilt > threshold * threshold ) _gearHold = .16f;
		if ( _gearHold <= 0f )
		{
			if ( _gears is not null ) StopTraverse();
			return;
		}
		if ( _gears is null || !_gears.IsPlaying )
		{
			if ( _gearRetry > 0f ) return;
			_gearRetry = .22f;
			_gears = Sound.Play( _traverseAudio ??= StAsset.Audio( TraverseSound, "sounds/st_armor/drive.sound", "sounds/satellite_support/mount_traverse.sound" ), WorldPosition, .055f );
			if ( _gears is null ) return;
			_gears.Pitch = .94f;
			_gears.Volume = .105f;
			_gears.DopplerScale = 0f;
		}
		_gears.Position = Traverse.WorldPosition;
		bool local = _local.IsValid();
		_gears.SpacialBlend = local ? 0f : 1f;
		_gears.DistanceAttenuation = !local;
		_gears.OcclusionEnabled = !local;
	}

	private void Audio( bool occupied )
	{
		if ( !_local.IsValid() && Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - WorldPosition).LengthSquared > 16000000f )
		{
			_engine?.Stop( .18f ); _engine = null;
			_treads?.Stop( .18f ); _treads = null;
			if ( _gears is not null ) StopTraverse();
			_oldHeading = Heading; _oldLift = Lift;
			// Reports travel further than the motor. Never silence the main shot.
			if ( FiredAt != _reported && Age < .36f ) SatelliteReportMix.Project( Sound.Play( ReportSound, Bore ), Bore, Scene, false );
			_reported = FiredAt;
			return;
		}
		float load = MathX.Clamp( StTrackedVehicle.Abs( Kmh ) / (RoadSpeed < 1f ? 1f : RoadSpeed) + StTrackedVehicle.Abs( _body.AngularVelocity.z ) * .45f, 0f, 1f );
		_rpm += ((occupied ? .23f + .77f * load : 0f) - _rpm) * MathX.Clamp( Time.Delta * 3f, 0, 1 );
		var motorSound = WeaponSet == Abrams ? "sounds/st_armor/turbine.sound" :
			Modern || Caliber == 85 || Caliber == 152 ? "sounds/st_armor/diesel.sound" : "sounds/st_armor/petrol.sound";
		_engine = Layer( _engine, _driveAudio ??= StAsset.Audio( MotorSound, motorSound, "sounds/satellite_support/tracked_motor.sound" ), _rpm * .45f + (occupied ? .27f : 0f), .59f + _rpm * .86f );
		_linksAudio ??= StAsset.Audio( TrackSound, "sounds/st_armor/links.sound", "" );
		if ( _linksAudio.Length > 0 ) _treads = Layer( _treads, _linksAudio, load * .30f, .72f + load * .55f );
		TraverseAudio( occupied, StTrackedVehicle.Delta( Heading - _oldHeading ), Lift - _oldLift );
		_oldHeading = Heading; _oldLift = Lift;
		if ( FiredAt != _reported )
		{
			_reported = FiredAt; _reload = 0;
			if ( Age < .36f ) SatelliteReportMix.Project( Sound.Play( ReportSound, Bore ), Bore, Scene, false );
		}
		if ( ChangedAt != _lastChange )
		{
			_lastChange = ChangedAt;
			if ( ChangedAt > FiredAt ) _reload = 0;
		}
		if ( LoadingAge >= Cycle ) return;
		if ( _reload == 0 && LoadingAge > .5f ) { Sound.Play( "sounds/satellite_support/mount_breech.sound", Traverse.WorldPosition ); _reload++; }
		if ( _reload == 1 && LoadingAge > 1.24f ) { Sound.Play( "sounds/satellite_support/mount_case.sound", Traverse.WorldPosition ); _reload++; }
		if ( _reload == 2 && LoadingAge > Cycle - 2.4f ) { Sound.Play( "sounds/satellite_support/mount_insert.sound", Traverse.WorldPosition ); _reload++; }
		if ( _reload == 3 && LoadingAge > Cycle - 1.3f ) { Sound.Play( "sounds/satellite_support/mount_ram.sound", Traverse.WorldPosition ); _reload++; }
		if ( _reload == 4 && LoadingAge > Cycle - .43f ) { Sound.Play( "sounds/satellite_support/mount_latch.sound", Traverse.WorldPosition ); _reload++; }
	}
	// Recycle a small set of world-space dust puffs. Do not parent the trail
	// to the running gear, since a deposited cloud stays behind at a turn.
	private ModelRenderer[] _dust;
	private float[] _birth;
	private Vector3[] _origin;
	private int _cursor;
	private TimeUntil _nextPuff;
	private void Wake()
	{
		float speed = Kmh;
		bool near = Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - WorldPosition).Length < 1650f;
		bool smoke = Hull < Integrity * .3f;
		if ( near && _nextPuff <= 0f && (StTrackedVehicle.Abs( speed ) > 6f || smoke) )
		{
			if ( _dust is null )
			{
				_dust = new ModelRenderer[10]; _birth = new float[10]; _origin = new Vector3[10];
			}
			int slot = _cursor++ % 10;
			bool hot = smoke && (slot % 2 == 0 || StTrackedVehicle.Abs( speed ) <= 6f);
			var point = hot ? new Vector3( -82f, 19f, 27f ) : new Vector3( speed < 0f ? 84f : -84f, slot % 2 == 0 ? Gauge : -Gauge, -32f );
			_nextPuff = .088f;
			if ( hot || Contact( point.x, point.y ) )
			{
				if ( !_dust[slot].IsValid() )
				{
					var obj = new GameObject( true, "Track dust" );
					obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
					obj.Tags.Add( "satellite_fx" );
					var puff = obj.Components.Create<ModelRenderer>();
					puff.Model = Model.Load( "models/satellite_support/fx/blast_volume.vmdl" );
					puff.MaterialOverride = Material.Load( "materials/satellite_support/support_air_dust.vmat" );
					puff.RenderType = ModelRenderer.ShadowRenderType.Off;
					if ( puff.SceneObject.IsValid() )
					{
						var so = puff.SceneObject;
						so.Batchable = false; so.Flags.IsOpaque = false; so.Flags.IsTranslucent = true; so.Flags.WantsPrePass = false;
					}
					_dust[slot] = puff;
				}
				_origin[slot] = WorldPosition + WorldRotation * point;
				_birth[slot] = Time.Now;
				_dust[slot].Enabled = true;
				_dust[slot].Attributes.Set( "PuffColor", hot ? new Vector3( .1f, .09f, .085f ) : new Vector3( .41f, .34f, .25f ) );
			}
		}
		if ( _dust is null ) return;
		for ( int i = 0; i < _dust.Length; ++i )
		{
			var puff = _dust[i];
			if ( !puff.IsValid() || !puff.Enabled ) continue;
			float t = (Time.Now - _birth[i]) / .87f;
			if ( t >= 1f || !near ) { puff.Enabled = false; continue; }
			var hot = smoke && (i % 2 == 0 || StTrackedVehicle.Abs( speed ) <= 6f);
			var pos = _origin[i] + Vector3.Up * t * (hot ? 72f : 20f) + Vector3.Left * (t * 6f);
			var radius = new Vector3( 1, 1, hot ? 1.4f : .65f ) * (9f + 36f * t);
			puff.WorldPosition = pos; puff.GameObject.LocalScale = radius * 2f;
			puff.Attributes.Set( "PlumeAge", t ); puff.Attributes.Set( "PuffOrigin", pos );
			puff.Attributes.Set( "PuffRadius", radius ); puff.Attributes.Set( "PuffDensity", (hot ? 1.7f : .44f) * (1f - t) * (1f - t) );
		}
	}

	private bool _inFlight;
	private Vector3 _round, _velocity;
	private GameObject _shooter;
	private void Burst( SatelliteFx effect, Vector3 pos, Vector3 dir, float size )
	{
		bool launch = effect == SatelliteFx.ShellLaunch;
		var go = Sandbox.GameObject.Clone( "effects/satellite_strike_presentation.prefab", new Transform( pos, Rotation.LookAt( dir ) ), null, false, "Armor FX" );
		if ( !go.IsValid() ) return;
		go.Flags |= GameObjectFlags.NotSaved;
		var fx = go.GetComponent<SatelliteStrikePresentation>( true );
		if ( !fx.IsValid() ) { go.Destroy(); return; }
		fx.Effect = (int)effect; fx.StartedAt = Time.Now; fx.Size = size;
		fx.Duration = launch ? 1.8f : 3f; fx.MountFx = Caliber == 88 ? 7 : 4;
		if ( _wreck ) fx.AudioOverride = "airframe_wreck";
		fx.SilentAudio = launch; fx.SurfaceNormal = dir; fx.VisualSeed = 1 + (int)(Time.Now * 100f) % 65530;
		go.Enabled = true; go.NetworkSpawn( true, null );
	}
	private Vector3 LaunchVelocity => Cradle.WorldRotation.Forward * (SelectedSpeed * 39.37f) + _body.Velocity;
	private float _fuseLeft;
	private TimeUntil _tail;
	[Sync( SyncFlags.FromHost )] public bool Guiding { get; set; }

	// A single short blast. The centre trace catches a muzzle against a wall;
	// the remaining traces use a fixed spread so the hit and tracer agree.
	private void Canister( Vector3 start, Player pilot )
	{
		var aim = Cradle.WorldRotation;
		for ( int i = -1; i < 16; ++i )
		{
			float cone = i < 0 ? 0f : i < 6 ? .046f : .089f;
			float angle = i < 6 ? 60f * i : 36f * (i - 6) + 18f;
			var offset = Rotation.FromRoll( angle ) * Vector3.Right;
			var dir = (aim * (Vector3.Forward + offset * cone)).Normal;
			var hit = Scene.Trace.Ray( start, start + dir * 3280f ).UseHitboxes()
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( hit.StartedSolid ) continue;
			float distance = hit.Hit ? hit.Distance : 3280f;
			if ( i % 4 == 0 && distance > 36f )
				AircraftEffects.Present( Scene, start, SatelliteFx.Tracer, .095f, distance, dir, silentAudio: true );
			if ( !hit.Hit ) continue;
			if ( i < 0 || i % 5 == 0 ) AircraftEffects.Present( Scene, hit.EndPosition + hit.Normal * 2f, SatelliteFx.TracerImpact, .45f, 13f, hit.Normal );
			var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
			if ( victim is null ) continue;
			var impact = new DamageInfo( 38f - 18f * distance / 3280f, pilot.GameObject, GameObject )
				{ Origin = start, Position = hit.EndPosition };
			impact.Tags.Add( "bullet" );
			victim.OnDamage( impact );
		}
	}

	// The range is sampled once, on firing. A closer obstacle still stops the round.
	private float ProgramBurst()
	{
		SightPoint( out float range );
		return range > 0f ? MathX.Clamp( range - Muzzle.x - 104f, 1f, 31000f ) : 6400f;
	}
	private void AirBurst( Vector3 point )
	{
		_inFlight = false;
		AircraftEffects.Present( Scene, point, SatelliteFx.ShellImpact, 2.3f, 176f, Vector3.Up, ignoreHull: GameObject );
		var splash = new DamageInfo( 185f, _shooter.IsValid() ? _shooter : GameObject, GameObject ) { Origin = point, Position = point };
		splash.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( point, 328f ), splash, .53f, GameObject, true );
	}
	private Vector3 Gravity => Vector3.Down * 386f;
	private void Fire( Player pilot )
	{
		var forward = Cradle.WorldRotation.Forward;
		var block = Scene.Trace.Ray( Cradle.WorldPosition, Bore ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( block.StartedSolid ) return;
		_inBore = Shell;
		_shooter = pilot.IsValid() ? pilot.GameObject : GameObject; FiredAt = Time.Now; _inFlight = true;
		_round = block.Hit ? block.EndPosition - forward * 3f : Bore;
		_velocity = LaunchVelocity;
		_body.Velocity -= forward * (Caliber * .13f);
		Burst( SatelliteFx.ShellLaunch, _round, forward, Caliber );
		if ( _inBore != 4 ) return;
		if ( WeaponSet == Abrams )
		{
			_inFlight = false;
			if ( pilot.IsValid() ) Canister( _round, pilot );
		}
		else if ( WeaponSet == Leopard ) _fuseLeft = block.Hit ? 1f : ProgramBurst();
		else if ( Guided ) { Guiding = true; _tail = 0f; }
	}
	private void Advance( float dt )
	{
		if ( Age > 4f ) { _inFlight = Guiding = false; return; }
		if ( Guided )
		{
			var driver = Driver;
			if ( !driver.IsValid() || driver.GameObject != _shooter ) Guiding = false;
			if ( Guiding )
			{
				var goal = Cradle.WorldRotation.Forward;
				_velocity = Vector3.Lerp( _velocity.Normal, goal, MathX.Clamp( dt * 4f, 0f, .32f ) ).Normal * _velocity.Length;
			}
			if ( _tail <= 0f )
			{
				_tail = .095f;
				AircraftEffects.Present( Scene, _round, SatelliteFx.Tracer, .12f, 136f, -_velocity.Normal, silentAudio: true );
			}
		}
		var gravity = Guided ? Vector3.Zero : Gravity;
		var end = _round + (_velocity + gravity * (.5f * dt)) * dt;
		bool airburst = WeaponSet == Leopard && _inBore == 4;
		if ( airburst )
		{
			var step = end - _round;
			if ( step.Length >= _fuseLeft ) end = _round + step.Normal * _fuseLeft;
			_fuseLeft -= step.Length;
		}
		var hit = Scene.Trace.Ray( _round, end ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( airburst && (hit.Hit || _fuseLeft <= 0f) )
		{
			AirBurst( hit.Hit ? hit.EndPosition + hit.Normal * 3f : end );
			return;
		}
		_velocity += gravity * dt;
		// Do not test behind solid geometry. A rotating blade can extend well outside the hull.
		var stop = hit.Hit ? hit.EndPosition : end;
		var air = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<AircraftDamageSystem>() : null;
		var rotor = Scene.Get<SatelliteMapSystem>().Cache.TraceParts( _round, stop, GameObject, true );
		if ( rotor != null ) { air = rotor.Target; stop = rotor.Point; }
		if ( _inBore == 1 && (air.IsValid() || hit.Hit) )
		{
			_inFlight = false;
			var puff = stop - _velocity.Normal * 6f;
			AircraftEffects.Present( Scene, puff, SatelliteFx.ScreenSmoke, 13f, 275f, Vector3.Up );
			return;
		}
		if ( air.IsValid() )
		{
			_inFlight = Guiding = false;
			var point = stop;
			air.ShellStrike( _shooter.IsValid() ? _shooter : GameObject, point, rotor != null ? rotor.Hub : -1 );
			// A direct hit has its own damage and final blast. No second radius hit.
			if ( air.Falling ) Burst( SatelliteFx.TracerImpact, point, -_velocity.Normal, 28f );
			return;
		}
		if ( !hit.Hit ) { _round = end; return; }
		_inFlight = Guiding = false;
		var pos = hit.EndPosition;
		var attacker = _shooter.IsValid() ? _shooter : GameObject;
		var victim = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<Component.IDamageable>() : null;
		var power = WeaponSet == Abrams ? 845f : WeaponSet == T90 ? (Guided ? 1320f : 910f) :
			WeaponSet == Leopard ? 880f : Caliber == 152 ? 1030f : Caliber == 88 ? 740f : Caliber == 85 ? 595f : 435f;
		var tank = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<StTrackedVehicle>() : null;
		if ( _inBore == 2 ) power *= 1.48f;
		if ( _inBore == 3 )
		{
			power *= .58f;
			_burnTarget = hit.GameObject.IsValid() ? hit.GameObject.GetComponentInParent<StTrackedVehicle>() : null;
			_igniter = attacker;
			BurnCenter = pos + hit.Normal * 6f;
			IgnitedAt = Time.Now; _burnTick = 0f;
		}
		if ( tank.IsValid() )
			tank.Receive( power, -_velocity.Normal, hit.Normal, attacker, pos );
		else if ( victim is not null )
		{
			var damage = new DamageInfo( power * 2f, attacker, GameObject ) { Origin = _round, Position = pos };
			damage.Tags.Add( "bullet" ); victim.OnDamage( damage );
		}
		Burst( SatelliteFx.ShellImpact, pos + hit.Normal * 2f, hit.Normal, Caliber * 1.5f );
		var splash = new DamageInfo( Caliber * (_inBore == 2 ? .18f : _inBore == 3 ? .65f : 1.12f), attacker, GameObject ) { Origin = pos, Position = pos };
		splash.Tags.Add( "explosion" );
		var exclude = tank.IsValid() ? tank.GameObject : victim is Component direct ? direct.GameObject : GameObject;
		RadiusDamage.ApplyDamage( new Sphere( pos + hit.Normal * 4f, Caliber * (_inBore == 2 ? .58f : 1.84f) ), splash, .55f, exclude, true );
	}
	public void OnDamage( DamageInfo damage )
	{
		if ( !Networking.IsHost || _wreck || !float.IsFinite( damage.Damage ) || damage.Damage <= 0f ) return;
		var prop = GetComponent<Prop>( true );
		if ( !prop.IsValid() ) return;
		prop.Health = 1000000000f;
		var dir = (damage.Origin - damage.Position).Normal;
		if ( dir.LengthSquared < .1f ) dir = (damage.Position - WorldPosition).Normal;
		if ( dir.LengthSquared < .1f ) dir = WorldRotation.Up;
		float scale = damage.Tags.Has( "bullet" ) && damage.Damage < 80f ? .055f : .44f;
		// Shared payload tags let the base play independently of this optional pack.
		float fraction = damage.Tags.Has( "st_bomb_direct" ) || damage.Tags.Has( "st_rocket_direct" ) ? 1f :
			damage.Tags.Has( "st_shell_direct" ) ? .69f : damage.Tags.Has( "st_dart" ) ? .64f :
			damage.Tags.Has( "st_swift" ) ? .82f : damage.Tags.Has( "st_atlas" ) ? .55f :
			damage.Tags.Has( "st_tern" ) ? .36f : damage.Tags.Has( "st_kite" ) ? .28f : 0f;
		// Pilot and gunner weapons keep their profile damage against other targets.
		// Aircraft blasts already have distance falloff and exclude the directly hit hull.
		if ( damage.Tags.Has( "st_air_cannon" ) ) scale = 1.48f;
		else if ( damage.Tags.Has( "st_air_mg" ) ) scale = .53f;
		else if ( damage.Tags.Has( "st_air_rocket" ) ) scale = 5.2f;
		else if ( damage.Tags.Has( "st_air_blast" ) ) scale = 1.85f;
		else if ( damage.Tags.Has( "st_air_splash" ) ) scale *= 4.1f;
		else if ( damage.Tags.Has( "st_shell_splash" ) ) scale *= 2.45f;
		else if ( damage.Tags.Has( "st_drone_splash" ) ) scale *= 1.85f;
		Receive( fraction > 0f ? Integrity * fraction : damage.Damage * scale, dir, dir, damage.Attacker, damage.Position, fraction );
	}
	private void Feedback( GameObject attacker, string zone, float lost, float fraction, bool fatal )
	{
		if ( !attacker.IsValid() || lost <= 0f ) return;
		var shooter = attacker.GetComponentInParent<Player>( true );
		if ( !shooter.IsValid() ) return;
		if ( shooter.IsLocalPlayer ) SatelliteHitDisplay.Show( shooter, GameObject, zone, lost, fraction, fatal );
		else if ( shooter.Network.Owner is not null )
		{
			using ( Rpc.FilterInclude( shooter.Network.Owner ) ) ConfirmDamage( shooter, zone, lost, fraction, fatal );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ConfirmDamage( Player shooter, string zone, float lost, float fraction, bool fatal )
	{
		SatelliteHitDisplay.Show( shooter, GameObject, zone, lost, fraction, fatal );
	}

	private void Receive( float power, Vector3 direction, Vector3 normal, GameObject attacker, Vector3 point, float contact = 0f )
	{
		if ( _wreck || !Networking.IsHost ) return;
		var p = WorldRotation.Inverse * (point - WorldPosition);
		float face = Vector3.Dot( WorldRotation.Forward, direction );
		float armor = face > .68f ? .56f : face < -.68f ? 1.26f : 1f;
		float impact = MathX.Clamp( StTrackedVehicle.Abs( Vector3.Dot( direction, normal ) ), .18f, 1f );
		float wear = power * impact * 1.45f / Integrity;
		float remaining = -1f;
		string zone;
		if ( p.z < -4f && StTrackedVehicle.Abs( p.y ) > Gauge * .67f )
		{
			zone = p.y > 0f ? "LEFT TRACK" : "RIGHT TRACK";
			if ( p.y > 0f ) remaining = _port = MathX.Clamp( _port - wear, 0, 1 );
			else remaining = _starboard = MathX.Clamp( _starboard - wear, 0, 1 );
			armor *= .62f;
		}
		else if ( p.z > 20f && StTrackedVehicle.Abs( p.x - Traverse.LocalPosition.x ) < 58f )
		{
			zone = Arc < 180f ? "GUN MOUNT" : "TURRET";
			remaining = _ring = MathX.Clamp( _ring - wear, 0, 1 ); armor *= .89f;
		}
		else if ( p.x < -_nose * .56f )
		{
			zone = "ENGINE"; remaining = _motor = MathX.Clamp( _motor - wear, 0, 1 ); armor *= 1.18f;
		}
		else zone = p.x > _nose * .6f ? "FRONT" : p.y > 0f ? "LEFT HULL" : "RIGHT HULL";
		var old = Hull;
		if ( contact > 0f )
		{
			bool critical = contact >= 1f || (contact >= .6f && zone == "ENGINE");
			power = critical ? Integrity : Integrity * contact * MathX.Clamp( armor, .8f, 1.05f );
			armor = impact = 1f;
		}
		Hull = MathX.Clamp( Hull - power * armor * impact, 0f, Integrity );
		Feedback( attacker, zone, old - Hull, remaining < 0f ? Hull / Integrity : remaining, Hull <= 0f );
		if ( Hull > 0f ) return;
		_wreck = true; DestroyedAt = Time.Now;
		var user = Driver;
		if ( user.IsValid() ) Eject( user.Controller );
		foreach ( var seat in GetComponentsInChildren<StTrackedSeat>() )
		{
			var rider = seat.GetOccupant();
			if ( rider.IsValid() ) seat.Eject( rider );
			var gun = seat.GetComponent<SatelliteCrewGun>();
			if ( gun.IsValid() ) gun.Enabled = false;
		}
		Burst( SatelliteFx.ShellImpact, FireOrigin, Vector3.Up, 158f );
		var fire = new DamageInfo( 355f, attacker, GameObject ) { Origin = WorldPosition, Position = WorldPosition };
		fire.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition, 265f ), fire, 1f, GameObject, true );
	}

	// A casemate vents through the roof, not the gun trunnion at the bow.
	private Vector3 FireOrigin => Arc >= 180f ? Traverse.WorldPosition : WorldPosition + WorldRotation * new Vector3( 26f, -2f, 51f );
	private GameObject _separated;
	private ModelRenderer[] _flames;
	private Vector3 _throwVelocity;
	private bool _landed;
	private Vector3 _spinAxis, _gunTip;
	private float _tumbleRate, _radius;
	private GameObject[] _scrap;
	private Vector3[] _scrapVelocity;
	private int _settled;

	private void ShedPlates()
	{
		if ( !Scene.Camera.IsValid() || (Scene.Camera.WorldPosition - WorldPosition).Length > 18000f ) return;
		var plate = FragmentModel;
		if ( plate is null && StAsset.Exists( "st_armor/field/rim_fragment.vmdl" ) ) plate = Model.Load( "st_armor/field/rim_fragment.vmdl" );
		if ( !plate.IsValid() || plate.IsError ) return;
		int count = SatelliteVfxSettings.GetQuality() < 2 ? 3 : 7;
		_scrap = new GameObject[count];
		_scrapVelocity = new Vector3[count];
		_settled = 0;
		for ( int i = 0; i < count; ++i )
		{
			var obj = WreckPart( "Torn armor" );
			_scrap[i] = obj;
			obj.WorldRotation = WorldRotation * Rotation.FromYaw( Heading + i * 137.5f );
			obj.WorldPosition = FireOrigin + obj.WorldRotation.Left * 22f + Vector3.Up * 6f;
			obj.WorldScale = Vector3.One * (.74f + .12f * (i % 5));
			var mesh = obj.Components.Create<ModelRenderer>();
			mesh.Model = plate;
			mesh.Tint = new Color( .62f, .52f, .46f );
			_scrapVelocity[i] = obj.WorldRotation.Left * (138f + i * 24f) + Vector3.Up * (244f + (i * 73f) % 258f);
			if ( _body.IsValid() ) _scrapVelocity[i] += _body.Velocity * .68f;
		}
	}

	private void UpdatePlates( float dt, float age )
	{
		if ( _scrap is null ) return;
		for ( int i = 0; i < _scrap.Length; ++i )
		{
			var part = _scrap[i];
			if ( !part.IsValid() ) continue;
			if ( age > 11f + i * .42f ) { part.Destroy(); continue; }
			if ( (_settled & (1 << i)) != 0 ) continue;
			var v = _scrapVelocity[i] + Scene.PhysicsWorld.Gravity * dt;
			var from = part.WorldPosition;
			var trace = Scene.Trace.Ray( from, from + v * dt ).Radius( 1.65f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "satellite_fx", "trigger", "player" ).Run();
			part.WorldPosition = trace.Hit ? trace.EndPosition + trace.Normal * .45f : from + v * dt;
			part.WorldRotation *= Rotation.FromAxis( new Vector3( 1f, i % 2 == 0 ? .46f : -.44f, .31f ).Normal, (245f + i * 53f) * dt );
			if ( trace.Hit )
			{
				v = (v - trace.Normal * (1.31f * Vector3.Dot( v, trace.Normal ))) * .49f;
				if ( v.Length < 74f && trace.Normal.z > .37f )
				{
					_settled |= 1 << i;
					part.WorldRotation = Rotation.LookAt( Vector3.Cross( trace.Normal, Rotation.FromYaw( 137f * i ).Forward ), trace.Normal );
				}
			}
			_scrapVelocity[i] = v;
		}
		if ( age > 15f ) _scrap = null;
	}

	private void Tumble( float dt )
	{
		var from = _separated.WorldPosition;
		var prev = _separated.WorldRotation;
		var rot = Rotation.FromAxis( _spinAxis, _tumbleRate * dt ) * prev;
		_throwVelocity += Scene.PhysicsWorld.Gravity * dt;
		var next = from + _throwVelocity * dt;
		// Sweep both the roof and the end of the gun. Settle on the actual contact plane.
		var trace = Scene.Trace.Ray( from, next ).Radius( _radius * .72f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "satellite_fx", "trigger", "player" ).Run();
		Vector3 contact = Vector3.Zero;
		for ( int i = 0; i < 3; i++ )
		{
			var offset = i == 0 ? _gunTip : new Vector3( i == 1 ? -_radius * .57f : _radius * .41f, 0f, _radius * .69f );
			float radius = i == 0 ? 4f : _radius * .57f;
			var probe = Scene.Trace.Ray( from + prev * offset, next + rot * offset ).Radius( radius )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "satellite_fx", "trigger", "player" ).Run();
			if ( !probe.Hit || probe.StartedSolid || (trace.Hit && probe.Fraction >= trace.Fraction) ) continue;
			contact = offset;
			trace = probe;
		}
		if ( trace.Hit && !trace.StartedSolid )
		{
			next = trace.EndPosition - rot * contact + trace.Normal * .7f;
			float speed = Vector3.Dot( _throwVelocity, trace.Normal );
			if ( speed < 0f ) _throwVelocity = (_throwVelocity - trace.Normal * (1.24f * speed)) * .69f;
			if ( contact.Length > _radius * 1.5f )
			{
				// Lever the breech down after a muzzle-first contact.
				_spinAxis = Vector3.Cross( rot * contact, trace.Normal ).Normal;
				_tumbleRate = 52f;
			}
			else _tumbleRate *= .51f;
			if ( trace.Normal.z > .45f && _throwVelocity.Length < 64f )
			{
				var normal = trace.Normal;
				var direction = rot.Forward - normal * Vector3.Dot( rot.Forward, normal );
				if ( direction.Length < .05f ) direction = Vector3.Cross( normal, rot.Left );
				float roll = Vector3.Dot( rot.Left, normal ) > 0f ? 98f : -98f;
				rot = Rotation.LookAt( direction.Normal, normal ) * Rotation.FromRoll( roll );
				// Rest on the side plate. Tall aerials cannot support an inverted turret.
                bool churchill = Shoe is not null && Shoe.Name.Contains( "/churchill/" );
                float height = Caliber == 88 ? 52f : Caliber == 85 ? (roll > 0f ? 41f : 39.6f) :
                    churchill ? (roll > 0f ? 41.3f : 44f) : (roll > 0f ? 38.8f : 42.3f);
				float gun = 4f - Vector3.Dot( rot * _gunTip, normal );
				if ( gun > height )
				{
					rot = Rotation.FromAxis( Vector3.Cross( direction.Normal, normal ).Normal, MathX.Clamp( (gun - height) * 58f / _gunTip.Length, 0f, 30f ) ) * rot;
					gun = 4f - Vector3.Dot( rot * _gunTip, normal );
				}
				var surface = trace.EndPosition - normal * (contact.Length == 0f ? _radius * .72f : contact.Length > _radius * 1.5f ? 4f : _radius * .57f);
				next += normal * ((height > gun ? height : gun) - Vector3.Dot( next - surface, normal ));
				_landed = true;
			}
		}
		_separated.WorldPosition = next;
		_separated.WorldRotation = rot;
	}




	private void ClearWreck()
	{
		if ( _scrap is not null ) foreach ( var item in _scrap ) if ( item.IsValid() ) item.Destroy();
		_scrap = null;
		if ( _separated.IsValid() ) _separated.Destroy();
		if ( _flames is not null )
			foreach ( var flame in _flames ) if ( flame.IsValid() ) flame.GameObject.Destroy();
		_flames = null;
	}
	private GameObject WreckPart( string name )
	{
		var go = new GameObject( true, name );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.NetworkMode = NetworkMode.Never;
		go.Tags.Add( "satellite_fx" );
		return go;
	}
	private void UpdateWreck()
	{
		_wreck = true;
		float age = Time.Now - DestroyedAt;
		if ( age > 48f ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		if ( !Traverse.IsValid() ) return;
		if ( _flames is null )
		{
			if ( _links.IsValid() ) { _links.Enabled = false; Belts.Enabled = true; }
			// Live prefab instances may predate the optional wreck model fields.
			if ( Shoe is not null && !Shoe.IsError && Shoe.Name.StartsWith( "st_armor/" ) && Shoe.Name.EndsWith( "/shoe.vmdl" ) )
			{
				if ( BurnedHull is null || BurnedHull.IsError ) BurnedHull = Model.Load( Shoe.Name.Replace( "/shoe.vmdl", "/wreck.vmdl" ) );
				if ( Arc >= 180f && (TurretBase is null || TurretBase.IsError) ) TurretBase = Model.Load( Shoe.Name.Replace( "/shoe.vmdl", "/basket.vmdl" ) );
			}
			Stop();
			foreach ( var mesh in GetComponentsInChildren<ModelRenderer>( true ) )
			{
				if ( !mesh.IsValid() || mesh.GameObject.GetComponentInParent<Player>( true ).IsValid() ) continue;
				if ( mesh.GameObject.Name == "Hull" && BurnedHull is not null && !BurnedHull.IsError )
				{
					mesh.Model = BurnedHull;
					mesh.Tint = new Color( .255f, .214f, .19f );
				}
				else mesh.Tint = new Color( .24f, .208f, .184f );
			}
			if ( Arc >= 180f )
			{
				_separated = WreckPart( "Thrown turret" );
				_separated.WorldTransform = Traverse.WorldTransform;
				if ( TurretBase is not null && !TurretBase.IsError )
				{
					var basket = _separated.Components.Create<ModelRenderer>();
					basket.Model = TurretBase;
					basket.Tint = new Color( .62f, .50f, .41f );
				}
				foreach ( var source in Traverse.GetComponentsInChildren<ModelRenderer>( true ) )
				{
					var clone = new GameObject( _separated, true, "Scorched armor" );
					clone.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
					clone.WorldTransform = source.WorldTransform;
					var mesh = clone.Components.Create<ModelRenderer>();
					mesh.Model = source.Model; mesh.Tint = source.Tint;
					source.Enabled = false;
				}
				_gunTip = Traverse.WorldRotation.Inverse * (Bore - Traverse.WorldPosition);
				_radius = Modern ? 54f : Caliber == 88 ? 49f : 38f;
				float side = Rotation.FromYaw( DestroyedAt * 179f ).Forward.y >= 0f ? 1f : -1f;
				_spinAxis = (Traverse.WorldRotation.Forward * side + Vector3.Up * .22f).Normal;
				_tumbleRate = 127f + Caliber * .23f;
				_throwVelocity = Vector3.Up * (471f + Caliber * .47f) + Traverse.WorldRotation.Left * (193f * side) - Traverse.WorldRotation.Forward * 56f;
				if ( _body.IsValid() ) _throwVelocity += _body.Velocity * .56f;
				if ( Networking.IsHost )
					foreach ( var box in GetComponents<BoxCollider>() ) if ( box.Center.z > 20f && box.Scale.x < (Modern ? 125f : 100f) ) box.Enabled = false;
				_landed = false;
			}
			if ( age < 1f ) ShedPlates();
			_flames = new ModelRenderer[9];
			for ( int i = 0; i < _flames.Length; i++ )
			{
				var puff = SatelliteFxMesh.AddAirDust( WreckPart( "Hull fire" ) );
				if ( !puff.IsValid() ) continue;
				puff.Attributes.Set( "PlumeSeed", new Vector3( 32, 71, 13 ) * i + WorldPosition );
				_flames[i] = puff;
			}
		}
		float step = MathX.Clamp( Time.Delta, 0f, .06f );
		UpdatePlates( step, age );
		if ( _separated.IsValid() && !_landed )
		{
			// Substep so that large frame deltas cannot bury the barrel.
			while ( step > .00001f && !_landed )
			{
				float dt = step > .012f ? .012f : step;
				Tumble( dt );
				step -= dt;
			}
			if ( age > 7f ) _landed = true;
		}
		float distance = Scene.Camera.IsValid() ? (Scene.Camera.WorldPosition - WorldPosition).Length : 30000f;
		bool near = distance < 18000f;
		for ( int i = 0; i < _flames.Length; i++ )
		{
			var puff = _flames[i];
			if ( !puff.IsValid() ) continue;
			puff.Enabled = near && age < 41f && (distance < 5400f || i % 2 == 0);
			if ( !puff.Enabled ) continue;
			bool fire = i < 4;
			float t = (age / (fire ? .64f : 3.8f) + i * (fire ? .25f : .2f)) % 1f;
			if ( i == 0 ) t = .16f + .065f * Rotation.FromYaw( age * 827f ).Forward.y;
			float fade = MathX.Clamp( (41f - age) / 11f, 0f, 1f );
			var radius = Arc >= 180f ? 19f : 12f;
			var off = WorldRotation * Rotation.FromYaw( i * 139f ).Forward * (fire ? radius * .55f : 10f);
			var pos = FireOrigin + off + Vector3.Up * (fire ? 10f + (i % 2 == 0 ? 34f : 48f) * t : 37f + 230f * t);
			if ( !fire ) pos += Vector3.Left * (t * t * 80f);
			var r = fire ? radius * (1.11f - .55f * t) : 30f + 75f * t;
			puff.Attributes.Set( "WreckHeat", fire ? fade * (.99f - .42f * t) : .0f );
			puff.Attributes.Set( "PlumeAge", fire ? t * .9f : t * 3f );
			SatelliteFxMesh.Smoke( puff, pos, new Vector3( r, r, fire ? 12f + (i % 2 == 0 ? 35f : 45f) * t : r * 1.26f ), new Vector3( .07f, .058f, .05f ), fade * (fire ? 8.5f : 7f) * t * (1f - t) );
		}
	}

	private CameraComponent _filtered;
	private static float Ramp( float x )
	{
		x = MathX.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	private ModelRenderer[] _embers;
	private void BurnDamage()
	{
		if ( Time.Now - IgnitedAt >= 6f || _burnTick > 0f ) return;
		_burnTick = .42f;
		var owner = _igniter.IsValid() ? _igniter : GameObject;
		var d = new DamageInfo( 16f, owner, GameObject ) { Origin = BurnCenter, Position = BurnCenter };
		d.Tags.Add( "burn" );
		// Radius damage checks the origin, which can be outside the patch on long hulls.
		var direct = _burnTarget.IsValid() && _burnTarget.DestroyedAt < 0f ? _burnTarget.GameObject : null;
		if ( direct.IsValid() && (direct.WorldPosition - BurnCenter).Length < _burnTarget._nose + 48f )
		{
			var face = (BurnCenter - direct.WorldPosition).Normal;
			_burnTarget.Receive( 12f, face, face, owner, BurnCenter );
		}
		RadiusDamage.ApplyDamage( new Sphere( BurnCenter, 116f ), d, 0f, direct, true );
	}
	private void ClearBurn()
	{
		if ( _embers is not null )
			foreach ( var ember in _embers ) if ( ember.IsValid() ) ember.GameObject.Destroy();
		_embers = null;
	}
	private void UpdateBurn()
	{
		var age = Time.Now - IgnitedAt;
		if ( age < 0f || age >= 6f || !Scene.Camera.IsValid() || (Scene.Camera.WorldPosition - BurnCenter).Length > 12000f )
		{
			if ( _embers is not null ) ClearBurn();
			return;
		}
		if ( _embers is null )
		{
			_embers = new ModelRenderer[11];
			for ( int i = 0; i < _embers.Length; i++ ) _embers[i] = SatelliteFxMesh.AddAirDust( WreckPart( "Shell fire" ) );
		}
		for ( int i = 0; i < _embers.Length; i++ )
		{
			var flame = _embers[i];
			if ( !flame.IsValid() ) continue;
			var t = (age * (i < 9 ? 1.8f : .65f) + i * .31f) % 1f;
			var off = Rotation.FromYaw( i * 137f ).Forward * (i % 3 * 28f);
			var center = BurnCenter + off + Vector3.Up * (t * (i < 9 ? 30f : 112f));
			var fade = MathX.Clamp( 6f - age, 0f, 1f );
			flame.Attributes.Set( "PlumeSeed", new Vector3( 37f, 19f, 53f ) * i + BurnCenter );
			flame.Attributes.Set( "WreckHeat", i < 9 ? (.96f - .42f * t) * fade : 0f );
			flame.Attributes.Set( "PlumeAge", t );
			SatelliteFxMesh.Smoke( flame, center, new Vector3( 21, 21, i < 9 ? 34 : 51 ), new Vector3( .06f, .05f, .04f ), fade * 7.5f * t * (1f - t) );
		}
	}

	// Sample the same launch velocity and gravity as Advance. Keep the chase view cheap.
	private Vector3 SightPoint( out float range )
	{
		var origin = Cradle.WorldPosition;
		var muzzle = Bore;
		var scoped = SightBlend > .24f;
		var line = Scene.Trace.Ray( origin, muzzle )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		range = line.Hit ? line.Distance : -1f;
		if ( line.Hit ) return line.EndPosition;
		if ( WeaponSet == Abrams && Shell == 4 )
		{
			var limit = muzzle + Cradle.WorldRotation.Forward * 3280f;
			var spread = Scene.Trace.Ray( muzzle, limit ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( !spread.Hit ) return limit;
			range = (spread.EndPosition - origin).Length;
			return spread.EndPosition;
		}
		var v = LaunchVelocity;
		var start = muzzle;
		var step = 2000f / (SelectedSpeed * 39.37f);
		var gravity = Shell == 4 && WeaponSet == T90 ? Vector3.Zero : Gravity;
		for ( int i = 1; i <= (scoped ? 10 : 4); ++i )
		{
			var time = step * (scoped ? (i <= 4 ? i : 4 + 2 * (i - 4)) : i * i);
			var end = muzzle + v * time + gravity * (.5f * time * time);
			var hit = Scene.Trace.Ray( start, end ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( hit.Hit )
			{
				range = (hit.EndPosition - origin).Length;
				return hit.EndPosition;
			}
			start = end;
		}
		return start;
	}
	// Fire and LaunchVelocity use the cradle. Barrel is a cosmetic recoil mesh.
	// Stop short of cover if the physical muzzle has passed through it.
	private Transform BoreSight()
	{
		var pivot = Cradle.WorldPosition;
		var tip = Bore;
		var wall = Scene.Trace.Ray( pivot, tip ).Radius( 3f ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "satellite_fx", "player" ).Run();
		var eye = wall.StartedSolid ? pivot : wall.Hit ? wall.EndPosition : tip;
		return new Transform( eye, Cradle.WorldRotation );
	}
	public override Transform CalculateEyeTransform( PlayerController player )
	{
		if ( !Cradle.IsValid() ) return base.CalculateEyeTransform( player );
		var approach = StTrackedVehicle.Ramp( SightBlend / .59f );
		if ( approach >= 1f ) return BoreSight();

		// Mouse angles are orders for the traverse motor, not the current barrel angle.
		var orbit = _local.IsValid() ? WorldRotation * Rotation.FromYaw( _yaw ) * Rotation.FromPitch( -_pitch ) : Cradle.WorldRotation;
		var head = WorldPosition + WorldRotation.Up * 91f;
		var chase = WorldPosition + WorldRotation.Up * 105f - orbit.Forward * 387f;
		var hit = Scene.Trace.Ray( head, chase ).Radius( 7f ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx", "player" ).Run();
		var eye = hit.Hit ? hit.EndPosition : chase;
		var rot = orbit * Rotation.FromPitch( 1.1f - Kick * .85f );
		if ( approach <= 0f ) return new Transform( eye, rot );
		var optic = BoreSight();
		var travel = Vector3.Lerp( eye, optic.Position, approach ) + WorldRotation.Up * ( 196f * approach * (1f - approach) );
		var sweep = Scene.Trace.Ray( head, travel ).Radius( 3f ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "satellite_fx", "player" ).Run();
		return new Transform( sweep.Hit ? sweep.EndPosition : travel, Rotation.Slerp( rot, optic.Rotation, approach ) );
	}
	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera || !_local.IsValid() || Driver != _local || !Cradle.IsValid() || !_body.IsValid() ) return;
		if ( !camera.RenderExcludeTags.Has( "viewmodel" ) ) { camera.RenderExcludeTags.Add( "viewmodel" ); _filtered = camera; }
		var eye = CalculateEyeTransform( _local.Controller );
		UpdateSight( camera, eye );
	}
	private void UpdateSight( CameraComponent camera, Transform eye )
	{
		camera.WorldPosition = eye.Position; camera.WorldRotation = eye.Rotation;
		float wide = AircraftPreferences.Get( 26 );
		camera.FieldOfView = wide + (AircraftPreferences.Get( 27 ) - wide) * StTrackedVehicle.Ramp( SightBlend );
		var target = SightPoint( out var range );
		var uv = camera.PointToScreenNormal( target, out var behind );
		if ( !_display.IsValid() )
		{
			_display = new GameObject( GameObject, true, "Armor HUD" );
			_display.NetworkMode = NetworkMode.Never;
			_display.Flags |= GameObjectFlags.NotSaved;
			var screen = _display.Components.Create<ScreenPanel>();
			screen.ZIndex = 22;
			_hud = screen.GetPanel()?.AddChild<StTrackedHud>();
		}
		if ( _hud is not null )
		{
			_hud.WeaponSet = WeaponSet;
			_hud.Guiding = Guiding;
			_hud.Jammed = Jammed;
			_hud.ShowAim( uv, Shell, Caliber, Kmh, Hull / Integrity, Cycle - LoadingAge, range, Heading, Lift, LoadingAge / Cycle, SightBlend, behind, StTrackedVehicle.Delta( Heading - _yaw ) );
		}
	}
	private GameObject _display;
	private StTrackedHud _hud;
	private void RestoreView()
	{
		if ( _filtered.IsValid() ) _filtered.RenderExcludeTags.Remove( "viewmodel" );
		_display?.Destroy(); _display = null; _hud = null;
		_filtered = null; _local = null; _zoom = 0f;
	}
	private void Stop()
	{
		RestoreView();
		_engine?.Stop( .18f ); _treads?.Stop( .14f ); StopTraverse();
		_engine = _treads = null;
		if ( _dust is not null )
		{
			foreach ( var p in _dust ) if ( p.IsValid() ) p.GameObject.Destroy();
			_dust = null;
		}
	}
	protected override void OnDisabled() { ClearBurn(); ClearWreck(); Stop(); base.OnDisabled(); }
	protected override void OnDestroy() { ClearBurn(); ClearWreck(); Stop(); base.OnDestroy(); }


	private BaseChair Station( int slot )
	{
		if ( slot == 1 ) return this;
		foreach ( var chair in GetComponentsInChildren<StTrackedSeat>() )
			if ( chair.Number == slot ) return chair;
		return null;
	}
	private BaseChair BoardingSeat( Component.IPressable.Event e )
	{
		if ( IsOpponent || !e.Source.IsValid() || _wreck || DestroyedAt >= 0f ) return null;
		var pc = e.Source.GameObject.GetComponentInParent<PlayerController>( true );
		if ( !pc.IsValid() || pc.GetComponentInParent<BaseChair>( true ).IsValid() ) return null;
		for ( int i = 1; i <= 3; i++ )
		{
			var seat = Station( i );
			if ( seat.IsValid() && !OccupantAt( seat ).IsValid() && seat.CanEnter( pc ) ) return seat;
		}
		return null;
	}
	bool IPressable.CanPress( IPressable.Event e ) => BoardingSeat( e ).IsValid();
	bool IPressable.Press( IPressable.Event e ) => Board( e );
	private bool Board( Component.IPressable.Event e )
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
		var text = seat == this ? "Drive / gunner" : seat.GetComponent<SatelliteCrewGun>().IsValid() ? "Machine gun" : "Crew seat";
		return new Component.IPressable.Tooltip( TooltipTitle, TooltipIcon, text, true, this );
	}
	private TimeUntil _swapWait;
	[Rpc.Host]
	public void SelectStation( int source, int dest )
	{
		if ( _wreck || DestroyedAt >= 0f || Rpc.Caller is null || _swapWait > 0f || source == dest || source < 1 || source > 3 || dest < 1 || dest > 3 ) return;
		var from = Station( source );
		var to = Station( dest );
		if ( !from.IsValid() || !to.IsValid() || !to.SeatPosition.IsValid() || OccupantAt( to ).IsValid() ) return;
		var pc = OccupantAt( from );
		if ( !pc.IsValid() || pc.Network.Owner != Rpc.Caller || pc.GetComponent<Player>() is not { Health: > 0 } ) return;
		_swapWait = .36f;
		using ( Rpc.FilterInclude( pc.Network.Owner ) ) from.Eject( pc );
		using ( Rpc.FilterInclude( pc.Network.Owner ) ) to.Sit( pc );
	}

	// Match the aircraft fallback after another vehicle leaves native Use disabled.
	// Only the first solid mount in the player's sight can handle the press.
	private void CheckMountUse()
	{
		if ( Mouse.Visible || Input.Suppressed ) return;
		var actor = Scene.Get<SatelliteMapSystem>().Cache.Local;
		if ( !actor.IsValid() || actor.Health <= 0 ) return;
		var pc = actor.Controller;
		if ( !pc.IsValid() || pc.EnablePressing || !pc.Enabled || !pc.UseInputControls || !pc.UseCameraControls ||
			!pc.Body.IsValid() || !pc.Body.Enabled || pc.Hovered.IsValid() || pc.Pressed.IsValid() ||
			(pc.WorldPosition - WorldPosition).LengthSquared >= 65025f || pc.GetComponentInParent<BaseChair>( true ).IsValid() ||
			Player.IsHeld( actor.GameObject ) ) return;
		var eye = pc.EyeTransform;
		var hit = Scene.Trace.Ray( eye.Position, eye.Position + eye.Rotation.Forward * pc.ReachLength )
			.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( !hit.Hit || hit.StartedSolid || !hit.GameObject.IsValid() ||
			hit.GameObject.GetComponentInParent<StTrackedVehicle>() != this ) return;
		var e = new Component.IPressable.Event { Source = pc };
		var hint = GetTooltip( e );
		if ( hint.HasValue && pc.Tooltips.Count == 0 ) pc.Tooltips.Add( hint.Value );
		if ( Input.Pressed( string.IsNullOrWhiteSpace( pc.UseButton ) ? "use" : pc.UseButton ) ) Board( e );
		return;
	}
}

public sealed class StTrackedHud : Panel
{
	public int WeaponSet { get; set; }
	public bool Guiding { get; set; }
	public bool Jammed { get; set; }
	private static Color Green() => new Color( .42f, 1f, .55f );
	private readonly Label _drive, _gun, _status, _edge, _switch;
	private readonly Panel _cursor, _impact, _loading, _scope;
	private float _scopeWidth, _scopeHeight;
	private TimeUntil _next;

	public StTrackedHud()
	{
		Style.Width = Length.Percent( 100 ); Style.Height = Length.Percent( 100 );
		Style.PointerEvents = PointerEvents.None;
		_scope = Mark();
		_scope.Style.Set( "border-radius", "50%" );
		_scope.Style.Set( "box-shadow", "0 0 0 5000px #050907, inset 0 0 40px 10px #000b" );
		_scope.Style.Opacity = 0f;
		var center = _scope.AddChild<Panel>();
		center.Style.Position = PositionMode.Absolute;
		center.Style.Left = center.Style.Top = Length.Percent( 50f );
		for ( int sign = -1; sign <= 1; sign += 2 )
		{
			Bar( center, sign < 0 ? -310 : 14, -.5f, 296, 1 );
			for ( int i = 1; i <= 10; i++ )
			{
				float tick = i % 5 == 0 ? 10f : 4f;
				Bar( center, sign * i * 17f, -tick, 1, tick * 2f );
			}
		}
		Bar( center, -.5f, 14f, 1, 295 );
		for ( int i = 1; i <= 8; i++ ) Bar( center, -6, i * 19f, 12, 1 );
		_drive = TextLine( 4, 77 ); _gun = TextLine( 4, 80 ); _status = TextLine( 4, 83 );
		_switch = TextLine( 4, 87 );
		_switch.Style.PaddingLeft = 28;
		var rounds = Mark();
		rounds.Style.Left = Length.Percent( 4 ); rounds.Style.Top = Length.Percent( 87 );
		for ( int i = 0; i < 3; i++ )
		{
			Bar( rounds, i * 7 + 1, 5, 3, 10 );
			Bar( rounds, i * 7 + 2, 2, 1, 3 );
			Bar( rounds, i * 7, 16, 5, 1 );
		}
		_cursor = Mark(); _impact = Mark();
		Bar( _cursor, -18,-1,12,2 ); Bar( _cursor, 6,-1,12,2 );
		Bar( _cursor, -1,-13,2,7 ); Bar( _cursor, -1,6,2,7 );
		Bar( _impact, -2,-2,4,4 ); Bar( _impact, -9,-4,2,8 ); Bar( _impact, 7,-4,2,8 );
		_edge = TextLine( 50, 50 );
		_loading = AddChild<Panel>();
		_loading.Style.Position = PositionMode.Absolute;
		_loading.Style.Left = Length.Percent( 4 ); _loading.Style.Top = Length.Percent( 85.6f );
		_loading.Style.Height = 2; _loading.Style.BackgroundColor = Green();
	}
	private Panel Mark()
	{
		var p = AddChild<Panel>();
		p.Style.Position = PositionMode.Absolute; p.Style.Width = 1; p.Style.Height = 1;
		p.Style.Left = Length.Percent( 50 ); p.Style.Top = Length.Percent( 50 );
		return p;
	}
	private Label TextLine( float x, float y )
	{
		var l = AddChild<Label>();
		l.Style.Position = PositionMode.Absolute;
		l.Style.Left = Length.Percent( x ); l.Style.Top = Length.Percent( y );
		l.Style.FontFamily = "Roboto Mono"; l.Style.FontSize = 14; l.Style.FontWeight = 700;
		l.Style.Set( "text-shadow", "0 1px 3px #001307" );
		l.Style.FontColor = Green();
		return l;
	}
	private void Bar( Panel panel, float x, float y, float w, float h )
	{
		var p = panel.AddChild<Panel>();
		p.Style.Position = PositionMode.Absolute;
		p.Style.Left = x; p.Style.Top = y;
		p.Style.Width = w; p.Style.Height = h;
		p.Style.BackgroundColor = Green();
		p.Style.Set( "box-shadow", "0 0 2px #002208" );
	}
	public void ShowAim( Vector2 point, int shell, int caliber, float speed, float hp, float wait, float distance, float yaw, float elevation, float progress, float zoom, bool behind, float error )
	{
		_scope.Style.Opacity = MathX.Clamp( (zoom - .28f) * 2f, 0f, 1f );
		if ( zoom > .1f && (_scopeHeight != Box.Rect.Height || _scopeWidth != Box.Rect.Width) )
		{
			_scopeHeight = Box.Rect.Height; _scopeWidth = Box.Rect.Width;
			var radius = .482f * (_scopeWidth < _scopeHeight ? _scopeWidth : _scopeHeight) * ScaleFromScreen;
			_scope.Style.Width = _scope.Style.Height = radius * 2f;
			_scope.Style.MarginLeft = _scope.Style.MarginTop = -radius;
		}
		float aspect = Box.Rect.Height > 0f ? Box.Rect.Width / Box.Rect.Height : 1.78f;
		// The crosshair stays at screen centre. Only the smaller impact pip
		// tracks the projected trajectory while the turret catches up.
		bool showImpact = !behind && InView( point, zoom, aspect );
		_impact.Style.Opacity = showImpact ? 1f : 0f;
		_edge.Style.Opacity = showImpact ? 0f : 1f;
		if ( !showImpact )
		{
			_edge.Style.Left = Length.Percent( 48f + (error > 0f ? -29f : 29f) / aspect );
			_edge.Text = error > 0f ? "< GUN" : "GUN >";
		}
		if ( showImpact )
		{
			_impact.Style.Left = Length.Percent( point.x * 100f );
			_impact.Style.Top = Length.Percent( point.y * 100f );
		}
		if ( _next > 0f ) return;
		_next = .06f;
		_drive.Text = $"{(int)speed} KM/H    HULL {hp*100f:0}%";
		_gun.Text = $"AZ {(yaw+360f)%360f:000} DEG   EL {elevation:0.0} DEG";
		var state = wait > 0f ? $"RELOADING {wait:0.0}s" : "READY";
		var range = distance < 0f ? "---" : $"{distance * .0254f:0}";
		var kind = shell switch { 1 => "SMOKE", 2 => WeaponSet > 0 ? "APFSDS" : "AP", 3 => "INCENDIARY",
			4 => WeaponSet == 1 ? "CANISTER" : WeaponSet == 2 ? "GUIDED" : "AIRBURST", _ => "STANDARD" };
		if ( WeaponSet > 0 )
		{
			string name = WeaponSet == 1 ? "M256" : WeaponSet == 2 ? "2A46" : "L55";
			_gun.Text = $"{name}   AZ {(yaw+360f)%360f:000}   EL {elevation:0.0}   {shell+1}/5";
			if ( Guiding ) state = "GUIDING";
		}
		if ( Jammed ) state = "EMP";
		_status.Text = $"{caliber} MM   {kind}   {state}   {range} M";
		_switch.Text = $"[{AircraftPreferences.ShellKey()}] CHANGE SHELL";
		_loading.Style.Width = 154f * MathX.Clamp( progress, 0f, 1f );
	}
	private static bool InView( Vector2 point, float zoom, float aspect )
	{
		if ( !float.IsFinite( point.x ) || !float.IsFinite( point.y ) ||
			point.x < .03f || point.x > .97f || point.y < .03f || point.y > .97f ) return false;
		var dx = (point.x - .5f) * aspect;
		var dy = point.y - .5f;
		return zoom <= .45f || dx * dx + dy * dy < .21f;
	}
}


[Title( "Tank crew seat" ), Icon( "airline_seat_recline_normal" )]
public class StTrackedSeat : BaseChair
{
	[Property] public int Number { get; set; }
	private StTrackedVehicle Tank => GetComponentInParent<StTrackedVehicle>();
	public override Transform CalculateEyeTransform( PlayerController player )
	{
		var gun = GetComponent<SatelliteCrewGun>();
		if ( gun.IsValid() && gun.Vehicle.IsValid() ) return gun.CurrentOptics();
		return base.CalculateEyeTransform( player );
	}
	public override bool CanEnter( PlayerController pc ) => Tank.IsValid() && !Tank.IsOpponent && Tank.DestroyedAt < 0f && pc.IsValid()
		&& (pc.WorldPosition - Tank.WorldPosition).Length < 255f && !GetOccupant().IsValid() && base.CanEnter( pc );
	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) return;
		var pc = GetOccupant();
		if ( !pc.IsValid() || !Tank.IsValid() || Tank.DestroyedAt >= 0f || Mouse.Visible || Input.Suppressed ) return;
		var rider = pc.GetComponent<Player>();
		if ( !rider.IsValid() || !rider.IsLocalPlayer ) return;
		int key = AircraftPassengerSeat.NumberKey();
		if ( key >= 1 && key <= 3 && key != Number ) Tank.SelectStation( Number, key );
	}
}
