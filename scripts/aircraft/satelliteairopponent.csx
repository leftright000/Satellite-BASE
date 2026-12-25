using Sandbox;

// AI-specific flight director. All decisions and forces run on the owning host.
// Fly uses a dynamic rigidbody. Loss of control hands it back to normal flight physics.
public sealed class SatelliteAirOpponent
{
	private readonly SatelliteOpponent _contact = new SatelliteOpponent();
	private bool _started, _airborne, _peeling, _burstActive;
	private float _homeHeight, _side, _speed, _yaw, _pitch, _roll;
	private TimeUntil _plan, _pass, _burst, _pause, _avoid, _launchIn, _switchIn;
	private Vector3 _home, _outbound, _desired, _error;
	public Vector3 Axes { get; private set; }
	public float Power { get; private set; }
	public bool Fire { get; private set; }

	private static float Limit( float v, float n ) => MathX.Clamp( v, -n, n );
	private static float Abs( float v ) => v < 0f ? -v : v;
	private static float Wrap( float v ) => (v + 540f) % 360f - 180f;
	private static Vector3 Flat( Vector3 v )
	{
		// Also used for unit heading vectors whose horizontal projection is <= 1.
		var horizontal = v.WithZ( 0f );
		return horizontal.LengthSquared > .000001f ? horizontal.Normal : Vector3.Forward;
	}

	public bool Flying( AircraftController c ) => _airborne && c.EngineOn && c.Spool > .8f &&
		c.Damage.AvailablePower > .68f && c.Damage.Sections.x > .46f && c.Damage.Sections.y > .46f && c.Damage.Sections.z > .4f &&
		c.Damage.EngineEfficiency > .22f && c.Damage.ControlEfficiency > .19f && c.Damage.LiftEfficiency > .25f &&
		(!c.Configuration.Rotorcraft || (c.LostRotors & 3) == 0);

	private void Start( AircraftController c )
	{
		_home = c.WorldPosition;
		_homeHeight = c.Configuration.Rotorcraft ? 490f : c.IsJet ? 1250f : 1530f;
		_side = Game.Random.Float( 0f, 1f ) > .5f ? 1f : -1f;
		_started = true;
		_launchIn = 1.1f;
		if ( c.Configuration.Rotorcraft )
		{
			c.EngineOn = true;
			c.Spool = .67f;
			_airborne = true;
		}
	}

	private void Launch( AircraftController c )
	{
		if ( _launchIn > 0f ) return;
		_launchIn = 1f;
		// A Q spawn may be under a roof. Only enter the air through a clear
		// column, with a clear departure path and space to turn.
		var up = Vector3.Up;
		var roof = c.Scene.Trace.Sphere( 125f, _home + up * 145f, _home + up * _homeHeight )
			.IgnoreGameObjectHierarchy( c.GameObject ).WithoutTags( "satellite_fx", "trigger" ).Run();
		if ( roof.StartedSolid ) return;
		var height = roof.Hit ? roof.EndPosition.z - _home.z - 180f : _homeHeight;
		if ( height < 580f ) return;
		var spawn = _home + up * height;
		var delta = _contact.Point - spawn;
		var heading = _contact.Tracking ? Flat( delta ) : Flat( c.WorldRotation.Forward );
		if ( _contact.Tracking && delta.WithZ( 0f ).Length < 3650f ) heading = -heading;
		for ( int i = 0; i < 8; i++ )
		{
			var line = Rotation.FromYaw( (i % 2 == 0 ? 1f : -1f) * ((i+1)/2) * 45f ) * heading;
			var path = c.Scene.Trace.Sphere( c.IsJet ? 260f : 470f, spawn - line * 420f, spawn + line * 2600f )
				.IgnoreGameObjectHierarchy( c.GameObject ).WithoutTags( "satellite_fx", "trigger" ).Run();
			if ( path.StartedSolid || path.Hit ) continue;
			c.WorldPosition = spawn;
			c.WorldRotation = Rotation.LookAt( line );
			c.Spool = 1f;
			c.EngineOn = true;
			c.Throttle = .72f;
			c.GearUp = true;
			c.Body.Velocity = line * (c.IsJet ? 1250f : 825f);
			c.Body.AngularVelocity = Vector3.Zero;
			_airborne = true;
			_homeHeight = height;
			_yaw = c.WorldRotation.Angles().yaw;
			return;
		}
	}

	public void Think( AircraftController c )
	{
		if ( !_started ) Start( c );
		if ( _plan > 0f ) return;
		_plan = .085f;
		Fire = false;
		Power = 0f;
		Axes = Vector3.Zero;
		var rotor = c.Configuration.Rotorcraft;
		_contact.Observe( c.GameObject, c.WorldPosition + Vector3.Up * 24f, rotor ? 12500f : 23500f );
		if ( !_airborne ) { Launch( c ); if ( !_airborne ) return; }
		if ( !Flying( c ) || c.Fuel <= 0f || c.Abilities.Unarmed ) return;
		if ( !c.GearUp && c.Altitude > 4f && c.CanToggleGear ) c.GearUp = true;
		var gun = c.Abilities;
		// End a burst even if the last shot's cooldown spans the end of the timer.
		if ( _burstActive && _burst <= 0f )
		{
			_burstActive = false;
			_pause = Game.Random.Float( 1.05f, 1.85f );
		}
		if ( gun.PendingRounds == 0 && _switchIn <= 0f )
		{
			var heavy = _contact.Visible && _contact.Mounted && (_contact.Point - c.WorldPosition).Length > (rotor ? 1420f : 3200f);
			var preferred = c.Kind == AircraftKind.Bomber ? AircraftAbilityKind.Drop :
				gun.UtilityLoadout ? AircraftAbilityKind.Burst :
				heavy ? AircraftAbilityKind.Projectile : AircraftAbilityKind.Burst;
			gun.PickOpponentWeapon( preferred );
			_switchIn = 2.5f;
		}
		var drop = gun.SelectedKind == AircraftAbilityKind.Drop || gun.SelectedKind == AircraftAbilityKind.Field;
		var point = _contact.Tracking ? _contact.Point : _home;
		var delta = point - c.WorldPosition;
		var flat = Flat( delta );
		var distance = delta.WithZ( 0f ).Length;
		var rel = point + _contact.Motion * MathX.Clamp( distance / 2100f, 0f, 1.8f ) - c.WorldPosition;
		var dir = Flat( rel );
		var facing = Flat( c.WorldRotation.Forward );
		var aim = dir;
		var patrol = !_contact.Tracking;
		var floor = _home.z - c.Configuration.GearHeight;
		var localHeight = c.Altitude < 0f ? c.WorldPosition.z - floor : c.Altitude / .0254f;
		if ( !c.Grounded && c.Altitude >= 0f ) floor = c.WorldPosition.z - localHeight;
		float goalZ = floor + _homeHeight;
		if ( rotor )
		{
			var stand = patrol || drop ? 0f : 1490f;
			var tangent = Vector3.Cross( Vector3.Up, flat ) * _side;
			var drift = patrol || drop ? 0f : 126f * Rotation.FromYaw( Time.Now * 27f ).Forward.x;
			_desired = flat * Limit( (distance - stand) * .66f, 580f ) + tangent * drift;
			if ( patrol && distance < 140f ) aim = Rotation.FromYaw( _side * 12f ) * facing;
			if ( !patrol && !drop && point.z + 250f > goalZ ) goalZ = point.z + 250f;
			_pitch = Limit( Vector3.Dot( _desired, facing ) * .025f, 14f );
			_roll = Limit( Vector3.Dot( _desired, c.WorldRotation.Left ) * -.035f, 12f );
			if ( !patrol && !drop && distance < 3400f ) _pitch = Limit( Rotation.LookAt( delta ).Angles().pitch, 21f );
			if ( localHeight < 130f ) { _desired = Vector3.Zero; _pitch = _roll = 0f; }
			Power = Limit( (goalZ - c.WorldPosition.z) * .004f, 1f );
		}
		else
		{
			var ahead = Vector3.Dot( flat, facing );
			if ( !_peeling && (distance < (drop ? 750f : 1450f) || (distance < 3600f && ahead < -.25f)) )
			{
				_peeling = true;
				_outbound = facing;
				_pass = c.IsJet ? 3.25f : 5f;
				_side = -_side;
			}
			if ( _peeling && _pass <= 0f ) _peeling = false;
			if ( _peeling ) aim = _outbound;
			else if ( patrol && distance < 5100f ) aim = Rotation.FromYaw( _side * 72f ) * flat;
			_speed = c.IsJet ? 1390f : 870f;
			if ( !patrol && !drop && !_peeling && ahead > .84f )
			{
				goalZ = MathX.Clamp( point.z + distance * .12f, floor + 460f, floor + 5400f );
				if ( distance < 4900f ) _speed = 1120f;
			}
			_desired = facing * _speed;
			_pitch = 0f;
			Power = Limit( (.72f - c.Throttle) * 5f, 1f );
		}

		// Probe the actual path, not the view direction of a strafing rotorcraft.
		var forward = rotor && _desired.Length > 30f ? Flat( _desired ) : facing;
		var aheadHit = c.Scene.Trace.Sphere( rotor ? 135f : c.IsJet ? 235f : 390f,
			c.WorldPosition, c.WorldPosition + forward * (rotor ? 690f : 2400f) )
			.IgnoreGameObjectHierarchy( c.GameObject ).WithoutTags( "trigger", "satellite_fx", "player" ).Run();
		if ( aheadHit.Hit && !aheadHit.StartedSolid && localHeight > 160f ) _avoid = .9f;
		if ( _avoid > 0f )
		{
			aim = Rotation.FromYaw( _side * 75f ) * forward;
			goalZ = c.WorldPosition.z + 750f;
			if ( rotor ) _desired = -forward * 125f + aim * 210f;
			if ( _peeling ) _outbound = aim;
		}
		var vertical = Limit( (goalZ - c.WorldPosition.z) * .98f, rotor ? 205f : 385f );
		var ceiling = c.Scene.Trace.Ray( c.WorldPosition, c.WorldPosition + Vector3.Up * (rotor ? 390f : 540f) )
			.IgnoreGameObjectHierarchy( c.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( ceiling.Hit && vertical > 0f ) vertical = ceiling.Distance < 220f ? -105f : 0f;
		_desired = _desired.WithZ( vertical );
		_yaw = Rotation.LookAt( aim ).Angles().yaw;
		var yawError = Wrap( _yaw - c.WorldRotation.Angles().yaw );
		if ( !rotor )
		{
			_roll = Limit( -yawError * .84f, c.IsJet ? 49f : 26f );
			_pitch = Limit( Rotation.LookAt( _desired ).Angles().pitch, 18f );
			if ( !_peeling && !drop && !patrol && Abs( yawError ) < 19f && _avoid <= 0f )
				_pitch = Limit( Rotation.LookAt( rel ).Angles().pitch, 24f );
		}
		Axes = new Vector3( Limit( _pitch / 19f, 1f ), Limit( _roll / 35f, 1f ), Limit( -yawError / 35f, 1f ) );
		if ( _avoid > 0f || !c.EngineOn || c.Spool < .92f || patrol || !_contact.Engaged || localHeight < 165f ||
			Time.Now < gun.JammedUntil || _pause > 0f || (_peeling && !rotor) ) return;
		if ( gun.PendingRounds == 0 && !gun.Ready ) return;
		var start = gun.BotMuzzle;
		if ( !_contact.CanFire( c.GameObject, start ) ) return;
		if ( drop )
		{
			if ( distance > 3000f || delta.z > -100f ) return;
			var hit = gun.SightPoint();
			var driftTime = (hit - start).WithZ( 0f ).Length / MathX.Clamp( c.Body.Velocity.WithZ( 0f ).Length, 100f, 2600f );
			if ( (hit - (point + _contact.Motion * driftTime)).Length < (rotor ? 240f : 310f) || gun.PendingRounds > 0 ) Fire = true;
			return;
		}
		var shot = point - start;
		bool rocket = gun.SelectedKind == AircraftAbilityKind.Projectile;
		if ( shot.Length < (rocket ? 850f : 380f) || shot.Length > (rocket ? 6100f : gun.Reach) ) return;
		if ( rocket ) shot += (_contact.Motion - c.Body.Velocity) * MathX.Clamp( shot.Length / (gun.ProjectileSpeed + c.Body.Velocity.Length), 0f, 2.5f );
		if ( Vector3.Dot( shot.Normal, c.WorldRotation.Forward ) < (rotor ? .851f : .988f) ) return;
		if ( _burst <= 0f && gun.PendingRounds == 0 )
		{
			_burst = Game.Random.Float( .24f, .43f );
			_burstActive = !rocket;
			var offset = _contact.Mounted ? 38f : 29f;
			_error = c.WorldRotation.Left * Game.Random.Float( -offset, offset ) + Vector3.Up * Game.Random.Float( -14f, 16f );
		}
		gun.BotAim = (shot + _error + Vector3.Random * 7f).Normal;
		Fire = true;
	}

	public void Fly( AircraftController c, float dt )
	{
		var body = c.Body;
		if ( !body.MotionEnabled ) return;
		var rotor = c.Configuration.Rotorcraft;
		var rot = c.WorldRotation;
		var a = rot.Angles();
		var turn = c.IsJet ? 41f : rotor ? 46f : 24f;
		var rates = new Vector3( Limit( Wrap( _roll - a.roll ) * 2.7f, 88f ),
			Limit( Wrap( _pitch - a.pitch ) * 2.9f, 38f ), Limit( Wrap( _yaw - a.yaw ) * 2.2f, turn ) );
		var angular = (rot.Forward * rates.x + Rotation.FromYaw( a.yaw ).Left * rates.y + Vector3.Up * rates.z) * .0174533f;
		body.AngularVelocity = Vector3.Lerp( body.AngularVelocity, angular * c.Damage.ControlEfficiency, MathX.Clamp( dt * 7f, 0f, 1f ) );
		var goal = rotor ? _desired : Flat( rot.Forward ) * _speed + Vector3.Up * _desired.z;
		var correction = (goal - body.Velocity) * (rotor ? 1.55f : 2.8f);
		var lateral = AircraftFlightPhysics.Limit( correction.WithZ( 0f ), rotor ? 370f : c.IsJet ? 1520f : 835f );
		var lift = Limit( correction.z, rotor ? 240f : 540f );
		var power = c.Damage.EngineEfficiency * c.Spool;
		var force = lateral * power + Vector3.Up * ((-c.Scene.PhysicsWorld.Gravity.z + lift) * c.Damage.LiftEfficiency * power);
		AircraftFlightPhysics.Force( c, force );
	}
}
