using Sandbox;

[Title( "Aircraft Audio" ), Icon( "volume_up" )]
public sealed class AircraftAudio : Component
{
	[Property] public string EngineSound { get; set; }
	private AircraftController _aircraft;
	private AircraftAnimationBridge _animation;
	private SoundHandle _engine;
	private SoundHandle _load;
	private SoundHandle _wind;
	private SoundHandle _alert;
	private SoundHandle _transition;
	private SoundHandle _door;
	private SoundHandle _gear;
	private SoundHandle _cabin;
	private SoundHandle _damage;
	private SoundHandle _touchdown;
	private SoundHandle _damagedEngine;
	private SoundHandle _fire;
	private SoundHandle _leak;
	private SoundHandle _scrape;
	private SoundHandle _roll;
	private SoundHandle _brake;
	private SoundHandle _hatch;
	private SoundHandle _gearLock;
	// Each sustained layer owns its retry deadline; missing resources cannot flood the sound loader.
	private float[] _retryAt = new float[9];
	private AircraftKind _voice;
	private GameObject _engineAnchor;
	private float _volume, _starterAge;
	private bool _running;
	private float _doorProgress;
	private float _gearProgress;
	private float _hatchProgress;
	private int _doorDirection;
	private int _gearDirection;
	private int _hatchDirection;
	private int _gearLatch;
	private float _groundSpeed;
	private float _brakeQuiet;
	private bool _braking;
	private TimeUntil _brakeIn;
	private float _hullHealth = 1f;
	private bool _grounded;
	private float _airborneAt;
	private int _impactSequence;
	private float _lastImpactAt = -100f;
	private TimeUntil _warning;
	private TimeUntil _damageIn;
	private TimeUntil _landingIn;
	private TimeUntil _distanceCheck;
	private bool _near = true;
	private bool _observing;

	private static string EngineVoice( AircraftKind kind ) => kind switch
	{
		AircraftKind.Ka50 => "airframes/scout_rotor",
		AircraftKind.Ka27M => "airframes/utility_rotor",
		AircraftKind.Fighter1 => "airframes/interceptor",
		AircraftKind.Fighter2 => "airframes/multirole",
		AircraftKind.Fighter3 => "airframes/heavy_fighter",
		_ => "airframes/four_engine"
	};

	private static string StartupVoice( AircraftKind kind ) => kind switch
	{
		AircraftKind.Ka50 => "airframes/ka50_start",
		AircraftKind.Ka27M => "airframes/ka27m_start",
		AircraftKind.Fighter1 => "airframes/f22_start",
		AircraftKind.Fighter2 => "airframes/rafale_start",
		AircraftKind.Fighter3 => "airframes/su35_start",
		_ => "airframes/tu160_start"
	};

	private static string ShutdownVoice( AircraftKind kind ) => kind switch
	{
		AircraftKind.Ka50 => "airframes/ka50_stop",
		AircraftKind.Ka27M => "airframes/ka27m_stop",
		AircraftKind.Fighter1 => "airframes/f22_stop",
		AircraftKind.Fighter2 => "airframes/rafale_stop",
		AircraftKind.Fighter3 => "airframes/su35_stop",
		_ => "airframes/tu160_stop"
	};

	private SoundHandle Layer( SoundHandle handle, int slot, string name, Vector3 position, float volume, float pitch, bool local = false )
	{
		if ( volume < .006f )
		{
			handle?.Stop( .15f );
			_retryAt[slot] = 0f;
			return null;
		}
		if ( handle is null || !handle.IsPlaying )
		{
			// A missing sample on a client must not trigger a load every frame.
			if ( Time.Now < _retryAt[slot] ) return handle;
			_retryAt[slot] = Time.Now + 2f;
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

	protected override void OnStart()
	{
		_aircraft = GetComponent<AircraftController>();
		_animation = GetComponent<AircraftAnimationBridge>();
		foreach ( var child in GameObject.GetAllObjects( false ) )
			if ( child.Name == "audio_engine" ) { _engineAnchor = child; break; }
	}
	private Vector3 EnginePosition()
	{
		if ( _engineAnchor.IsValid() )
			for ( var parent = _engineAnchor; parent.IsValid(); parent = parent.Parent )
				if ( parent == GameObject ) return _engineAnchor.WorldPosition;
		return WorldPosition;
	}
	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying || !_aircraft.IsValid() ) { Stop(); return; }
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) { Stop(); return; }
		if ( (float)_distanceCheck <= 0f )
		{
			_distanceCheck = .5f;
			_near = (camera.WorldPosition - WorldPosition).LengthSquared < 10000f * 10000f;
		}
		if ( !_near ) { if ( _observing || _volume > 0f ) Stop(); return; }
		var enginePosition = EnginePosition();
		var rotor = _aircraft.Configuration.Rotorcraft;
		var pilot = _aircraft.Pilot;
		var localPilot = pilot.IsValid() && pilot.IsLocalPlayer;
		var cockpit = _aircraft.Cockpit && localPilot;
		var running = _aircraft.EngineOn;
		var damage = _aircraft.Damage;
		var destroyed = damage.IsValid() && damage.Destroyed;
		if ( _voice != _aircraft.Kind )
		{
			Stop();
			_voice = _aircraft.Kind;
		}
		var transitionName = running ? StartupVoice( _voice ) : ShutdownVoice( _voice );
		if ( destroyed ) { _transition?.Stop( .04f ); _transition = null; }
		if ( _observing && running != _running && !destroyed )
		{
			_transition?.Stop( .1f );
			_transition = SatelliteSpatialAudio.Play( transitionName, enginePosition, .05f );
			_starterAge = 0f;
		}
		if ( _transition is not null && _transition.IsPlaying )
		{
			_transition.Position = enginePosition;
			_transition.Volume = (cockpit ? .18f : .3f) * SatelliteSpatialAudio.Gain( transitionName );
			_transition.Pitch = _aircraft.Configuration.AudioPitch * SatelliteSpatialAudio.Pitch( transitionName );
		}
		_running = running;
		AnimateCues();
		GroundCues( destroyed, rotor );
		DamageCues( damage, enginePosition );
		// Blend on sample time so a different pitch or a short starter never gates the running voice.
		var bed = 1f;
		if ( running && _transition is not null && _transition.IsPlaying )
		{
			_starterAge += Time.Delta * _transition.Pitch;
			var phase = SatelliteSpatialAudio.StartupBlend( transitionName, _starterAge );
			bed = .19f + phase * .81f;
			_transition.Volume *= 1f - .94f * phase * phase;
		}
		var target = destroyed ? 0f : bed * _aircraft.Spool * (damage.IsValid() ? .12f + .88f * damage.AvailablePower : 1f) * (cockpit ? .19f : .44f);
		_volume += (target - _volume) * MathX.Clamp( Time.Delta * 3f, 0f, 1f );
		var throttle = _aircraft.Throttle;
		var burner = _aircraft.Afterburner;
		var pitch = _aircraft.Configuration.AudioPitch * (.58f + _aircraft.Spool * .34f + throttle * .18f + burner * .055f);
		_engine = Layer( _engine, 0, string.IsNullOrWhiteSpace( EngineSound ) ? EngineVoice( _voice ) : EngineSound, enginePosition, _volume, pitch );
		var loadVolume = _volume * throttle * throttle * (cockpit ? .31f : .72f) * (1f + .47f * burner);
		_load = Layer( _load, 1, rotor ? "airframes/blade_load" : "airframes/jet_load", enginePosition, loadVolume, pitch );
		var speed = MathX.Clamp( _aircraft.Airspeed / _aircraft.Configuration.MaxSpeed, 0f, 1.35f );
		_wind = Layer( _wind, 2, "airframes/airflow", WorldPosition, speed * speed * (cockpit ? .045f : .15f), .68f + speed * .45f );
		_cabin = Layer( _cabin, 3, rotor ? "airframes/rotor_cabin" : "airframes/jet_cabin", camera.WorldPosition,
			cockpit && !destroyed ? _volume / .19f * (.12f + throttle * .07f) : 0f, pitch, true );
		var liveDamage = damage.IsValid() && !destroyed;
		_damagedEngine = Layer( _damagedEngine, 4, rotor ? "rotor_damaged" : "jet_damaged", enginePosition,
			liveDamage ? _volume * MathX.Clamp( (.85f - damage.EngineEfficiency) / .6f, 0f, 1f ) * .45f : 0f, pitch );
		_fire = Layer( _fire, 5, "airframe_fire", enginePosition, liveDamage && damage.Burning ? .16f : 0f, 1f );
		_leak = Layer( _leak, 6, "fuel_leak", WorldPosition,
			liveDamage && _aircraft.Fuel > 0f && damage.FuelLeak > 0f ? .06f + MathX.Clamp( damage.FuelLeak * 5f, 0f, .04f ) : 0f, 1f );
		var emergency = _aircraft.State == AircraftLifecycle.Emergency;
		var shouldWarn = AircraftPreferences.Current.WarningSounds && localPilot && pilot.Health > 0f && !destroyed &&
			(_aircraft.Fuel < .12f || emergency || (damage.IsValid() && damage.Warning != ""));
		if ( !shouldWarn ) { _alert?.Stop( .1f ); _alert = null; }
		else if ( (float)_warning <= 0f )
		{
			_warning = 3f;
			_alert?.Stop( .1f );
			_alert = SatelliteSpatialAudio.PlayLocal( emergency ? "airframe_emergency" :
				_aircraft.Fuel < .12f ? "warning_fuel" : "warning_damage", .16f );
		}
		_observing = true;
	}

	private SoundHandle Cue( SoundHandle previous, string name, float volume )
	{
		previous?.Stop( .05f );
		var sound = SatelliteSpatialAudio.Play( name, WorldPosition );
		if ( sound is not null )
		{
			sound.Volume = volume * SatelliteSpatialAudio.Gain( name );
			sound.Pitch = SatelliteSpatialAudio.Pitch( name );
		}
		return sound;
	}

	private void AnimateCues()
	{
		if ( !_animation.IsValid() ) return;
		var door = _animation.DoorProgress;
		var gear = _animation.GearProgress;
		var hatch = _animation.HatchProgress;
		if ( _observing )
		{
			var doorDirection = door - _doorProgress > .0001f ? 1 : _doorProgress - door > .0001f ? -1 : 0;
			var gearDirection = gear - _gearProgress > .0001f ? 1 : _gearProgress - gear > .0001f ? -1 : 0;
			var hatchDirection = hatch - _hatchProgress > .0001f ? 1 : _hatchProgress - hatch > .0001f ? -1 : 0;
			if ( _animation.HasDoor && doorDirection != 0 && doorDirection != _doorDirection )
				_door = Cue( _door, doorDirection > 0 ? "airframes/door_open" : "airframes/door_close", .2f );
			if ( _animation.HasGear && gearDirection != 0 && gearDirection != _gearDirection )
				_gear = Cue( _gear, gearDirection > 0 ? "gear_retract" : "gear_extend", .22f );
			if ( _animation.HasHatch && hatchDirection != 0 && hatchDirection != _hatchDirection )
				_hatch = Cue( _hatch, hatchDirection > 0 ? "airframes/door_open" : "airframes/door_close", .18f );
			var endpoint = gear == 1f ? 1 : gear == 0f ? -1 : 0;
			if ( _animation.HasGear && endpoint != 0 && endpoint != _gearLatch && gear != _gearProgress )
			{
				_gearLock = Cue( _gearLock, "gear_lock", .18f );
				_gearLatch = endpoint;
			}
			// Tiny easing corrections around an endpoint must not unlock its audio latch.
			if ( gear > .01f && gear < .99f ) _gearLatch = 0;
			if ( doorDirection != 0 || door == 0f || door == 1f ) _doorDirection = doorDirection;
			if ( gearDirection != 0 || gear == 0f || gear == 1f ) _gearDirection = gearDirection;
			if ( hatchDirection != 0 || hatch == 0f || hatch == 1f ) _hatchDirection = hatchDirection;
		}
		else _gearLatch = gear >= .99f ? 1 : gear <= .01f ? -1 : 0;
		_doorProgress = door;
		_gearProgress = gear;
		_hatchProgress = hatch;
		if ( _door is not null && _door.IsPlaying ) _door.Position = WorldPosition;
		if ( _gear is not null && _gear.IsPlaying ) _gear.Position = WorldPosition;
		if ( _hatch is not null && _hatch.IsPlaying ) _hatch.Position = WorldPosition;
		if ( _gearLock is not null && _gearLock.IsPlaying ) _gearLock.Position = WorldPosition;
	}

	private void GroundCues( bool destroyed, bool rotor )
	{
		// Airspeed includes wind. Ground contact sounds use actual horizontal world motion only.
		var velocity = _aircraft.Velocity;
		var speed = new Vector3( velocity.x, velocity.y, 0f ).Length;
		var retracted = _animation.IsValid() && _animation.HasGear && _animation.GearProgress > .9f;
		var contact = _aircraft.Grounded && !rotor && speed > 25f;
		var scraping = contact && (destroyed || retracted);
		var rolling = contact && !scraping;
		_scrape = Layer( _scrape, 7, "airframe_scrape", WorldPosition,
			scraping ? MathX.Clamp( (speed - 25f) / 600f, 0f, .16f ) : 0f, .9f );
		_roll = Layer( _roll, 8, "wheel_roll", WorldPosition,
			rolling ? MathX.Clamp( (speed - 25f) / 900f, 0f, .14f ) : 0f, .8f + MathX.Clamp( speed / 1600f, 0f, .5f ) );
		// WheelBrake is host-only. Observe the same replicated deceleration on every listener instead.
		// A minimum speed loss and quiet-time latch reject telemetry jitter and one-shot chatter.
		var loss = _groundSpeed - speed;
		var damage = _aircraft.Damage;
		var impact = damage.IsValid() && damage.ImpactSequence != _impactSequence;
		var slowing = _observing && _grounded && rolling && !destroyed && !impact &&
			Time.Now - _lastImpactAt > .65f && speed >= 100f &&
			loss >= 20f && Time.Delta > 0f && loss / Time.Delta >= 250f;
		if ( slowing )
		{
			_brakeQuiet = 0f;
			if ( !_braking && (float)_brakeIn <= 0f )
			{
				_brakeIn = 1.5f;
				_brake = Cue( _brake, "wheel_brake", .15f );
			}
			_braking = true;
		}
		else
		{
			_brakeQuiet += Time.Delta;
			if ( !rolling || _brakeQuiet > .6f ) _braking = false;
		}
		if ( !rolling || destroyed ) { _brake?.Stop( .1f ); _brake = null; }
		if ( _brake is not null && _brake.IsPlaying ) _brake.Position = WorldPosition;
		_groundSpeed = speed;
	}

	private void DamageCues( AircraftDamageSystem damage, Vector3 enginePosition )
	{
		var impact = damage.IsValid() ? damage.ImpactSequence : 0;
		var destroyed = damage.IsValid() && damage.Destroyed;
		if ( _observing && impact != _impactSequence )
		{
			_lastImpactAt = Time.Now;
			// ImpactSequence also includes damage hits. Hull loss is the available replicated severity;
			// the existing damage presentation remains the sole explosion on destruction.
			if ( !destroyed && (float)_damageIn <= 0f )
			{
				_damageIn = .65f;
				var heavy = damage.IsValid() && _hullHealth - damage.HullHealth > .12f;
				_damage = Cue( _damage, heavy ? "airframe_collision_heavy" : "airframe_collision_light", heavy ? .23f : .18f );
			}
		}
		if ( !_observing || (!_aircraft.Grounded && _grounded) ) _airborneAt = Time.Now;
		if ( _observing && _aircraft.Grounded && !_grounded && !destroyed && Time.Now - _airborneAt > .3f &&
			Time.Now - _lastImpactAt > .35f && (float)_landingIn <= 0f )
		{
			_landingIn = .75f;
			_touchdown = Cue( _touchdown, "airframes/touchdown", .24f );
		}
		_impactSequence = impact;
		_hullHealth = damage.IsValid() ? damage.HullHealth : 1f;
		_grounded = _aircraft.Grounded;
		if ( _damage is not null && _damage.IsPlaying ) _damage.Position = enginePosition;
		if ( _touchdown is not null && _touchdown.IsPlaying ) _touchdown.Position = WorldPosition;
	}

	private void Stop()
	{
		_engine?.Stop( .2f ); _engine = null;
		_load?.Stop( .2f ); _load = null;
		_wind?.Stop( .2f ); _wind = null;
		_alert?.Stop( .1f ); _alert = null;
		_transition?.Stop( .1f ); _transition = null;
		_door?.Stop( .1f ); _door = null;
		_gear?.Stop( .1f ); _gear = null;
		_cabin?.Stop( .15f ); _cabin = null;
		_damage?.Stop( .1f ); _damage = null;
		_touchdown?.Stop( .1f ); _touchdown = null;
		_damagedEngine?.Stop( .15f ); _damagedEngine = null;
		_fire?.Stop( .15f ); _fire = null;
		_leak?.Stop( .15f ); _leak = null;
		_scrape?.Stop( .15f ); _scrape = null;
		_roll?.Stop( .15f ); _roll = null;
		_brake?.Stop( .1f ); _brake = null;
		_hatch?.Stop( .1f ); _hatch = null;
		_gearLock?.Stop( .1f ); _gearLock = null;
		_volume = 0f;
		_observing = false;
		_doorDirection = 0;
		_gearDirection = 0;
		_hatchDirection = 0;
		_gearLatch = 0;
		_groundSpeed = 0f;
		_braking = false;
		_brakeQuiet = 0f;
		_brakeIn = 0f;
		_warning = 0f;
		_damageIn = 0f;
		_landingIn = 0f;
		_lastImpactAt = -100f;
		for ( var i = 0; i < _retryAt.Length; i++ ) _retryAt[i] = 0f;
	}
	protected override void OnEnabled() { _distanceCheck = 0f; _near = true; }
	protected override void OnDisabled() => Stop();
	protected override void OnDestroy() => Stop();
}

