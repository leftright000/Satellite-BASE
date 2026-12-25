using Sandbox;

[Title( "Aircraft Animation Bridge" ), Icon( "animation" )]
public sealed class AircraftAnimationBridge : Component
{
	// A conventional tail hub is oriented in the prefab. Spin around its local Z.
	[Property] public float MainRadius { get; set; }
	[Property] public float TailRadius { get; set; }
	[Property] public int MainBlades { get; set; }
	[Property] public int TailBlades { get; set; }
	[Property] public float TailRatio { get; set; }
	[Property] public float MainBladeOffset { get; set; }
	[Property] public float TailBladeOffset { get; set; }
	[Property] public float TailBladeGap { get; set; }
	[Property] public float RotorRate { get; set; }
	private float _tailPhase;
	[Property] public GameObject UpperRotor { get; set; }
	[Property] public GameObject FlightDisplay { get; set; }
	[Property] public GameObject EngineDisplay { get; set; }
	[Property] public GameObject CrewDisplay { get; set; }
	private TimeUntil _refreshDisplay;
	private readonly WorldPanel[] _screens = new WorldPanel[3];
	private readonly Sandbox.UI.Label[] _rows = new Sandbox.UI.Label[9];

	private void Readout( int index, GameObject slot, string title, string line, string bottom )
	{
		if ( !slot.IsValid() ) return;
		var screen = _screens[index];
		if ( !screen.IsValid() )
		{
			var face = new GameObject( slot, true, "Local instruments" );
			face.NetworkMode = NetworkMode.Never;
			face.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			face.LocalPosition = Vector3.Zero;
			face.LocalRotation = Rotation.Identity;
			face.LocalScale = Vector3.One;
			screen = face.Components.Create<WorldPanel>( true );
			screen.PanelSize = new Vector2( 122, 122 );
			screen.RenderScale = index == 2 ? .4f : .52f;
			screen.Lighting = false;
			screen.InteractionRange = 0f;
			_screens[index] = screen;
		}
		screen.Enabled = true;
		var root = screen.GetPanel();
		if ( root is null ) return;
		root.Style.PointerEvents = Sandbox.UI.PointerEvents.None;
		root.Style.BackgroundColor = new Color( .007f, .022f, .017f );
		for ( int i = 0; i < 3; i++ )
		{
			var n = index * 3 + i;
			var row = _rows[n];
			if ( row is null || row.Parent != root )
			{
				row = root.AddChild<Sandbox.UI.Label>();
				_rows[n] = row;
				row.Style.Position = Sandbox.UI.PositionMode.Absolute;
				row.Style.Left = 0;
				row.Style.Top = 10 + i * 36;
				row.Style.Width = 122;
				row.Style.TextAlign = Sandbox.UI.TextAlign.Center;
				row.Style.WhiteSpace = Sandbox.UI.WhiteSpace.NoWrap;
				row.Style.FontFamily = "Roboto Mono";
				row.Style.FontSize = i == 0 ? 14 : 18;
				row.Style.FontColor = i == 0 ? new Color( .92f, .78f, .36f ) : new Color( .43f, 1f, .7f );
			}
			row.Text = i == 0 ? title : i == 1 ? line : bottom;
		}
	}

	private void UpdateInstruments()
	{
		if ( !FlightDisplay.IsValid() || _refreshDisplay > 0f ) return;
		var camera = Scene.Camera;
		bool visible = camera.IsValid() && (camera.WorldPosition - FlightDisplay.WorldPosition).LengthSquared < 380f * 380f;
		if ( !visible || (!_craft.EngineOn && _craft.Spool < .08f) )
		{
			for ( int i = 0; i < 3; i++ )
				if ( _screens[i].IsValid() ) _screens[i].Enabled = false;
			_refreshDisplay = .24f;
			return;
		}
		_refreshDisplay = .1f;
		var speed = $"{_craft.Airspeed * .09144f:0} KM/H";
		var altitude = _craft.Altitude < 0f ? "--- M" : $"{_craft.Altitude:0} M";
		Readout( 0, FlightDisplay, "FLT / AGL", speed, altitude );
		var alert = _craft.Damage.IsValid() ? _craft.Damage.Alert() : "";
		Readout( 1, EngineDisplay, "ENG / FUEL", alert.Length > 0 ? alert : $"RPM {_craft.Spool * 100f:0}%", $"FUEL {_craft.Fuel * 100f:0}%" );
		Readout( 2, CrewDisplay, "CREW / AGL", speed, altitude );
	}


	[Property] public GameObject LowerRotor { get; set; }
	[Property] public GameObject Door { get; set; }
	[Property] public GameObject SecondDoor { get; set; }
	[Property] public bool SlidingDoors { get; set; }
	[Property] public float DoorTravel { get; set; } = -59f;
	[Property] public float DoorAngle { get; set; } = -70f;
	[Property] public float DoorRelease { get; set; }
	[Property] public float GearTravel { get; set; } = 18f;
	[Property] public GameObject LeftSurface { get; set; }
	[Property] public GameObject RightSurface { get; set; }
	[Property] public GameObject RecoilMount { get; set; }
	[Property] public GameObject BayHatch { get; set; }
	[Property] public GameObject Gear { get; set; }
	[Property] public GameObject SweepPort { get; set; }
	[Property] public GameObject SweepStarboard { get; set; }
	[Property] public GameObject LeftFlap { get; set; }
	[Property] public GameObject RightFlap { get; set; }
	[Property] public GameObject LeftAileron { get; set; }
	[Property] public GameObject RightAileron { get; set; }
	[Property] public Vector3 LeftFlapAxis { get; set; }
	[Property] public Vector3 RightFlapAxis { get; set; }
	[Property] public Vector3 LeftAileronAxis { get; set; }
	[Property] public Vector3 RightAileronAxis { get; set; }
	[Property] public bool ModularGear { get; set; }
	[Property] public bool FixedGear { get; set; }
	[Property] public bool SpinWheels { get; set; }
	public float SweepDegrees { get; private set; }
	public float FlapDegrees { get; private set; }
	public float AileronDegrees { get; private set; }
	private readonly System.Collections.Generic.List<GameObject> _wheelNodes = new();
	private readonly System.Collections.Generic.List<Rotation> _wheelRest = new();
	private readonly System.Collections.Generic.List<float> _wheelRadii = new();

	private Vector3 _lastWheelPosition;
	private float _renderedSweep;
	// Audio observes the same eased state as the visible parts; it never drives their motion.
	public float DoorProgress => _door;
	public float GearProgress => _gear;
	public float HatchProgress => _lastHatch;
	public bool HasDoor => Door.IsValid() || SecondDoor.IsValid();
	public bool HasGear => Gear.IsValid();
	public bool WheelSupported { get; private set; }
	public bool HasHatch => BayHatch.IsValid();
	private AircraftController _craft;
	internal AircraftController Airframe => _craft;
	private Rotation _upperRest;
	private Rotation _lowerRest;
	private Rotation _doorRest;
	private Rotation _secondDoorRest;
	private Vector3 _doorPosition;
	private Vector3 _secondDoorPosition;
	private Rotation _leftRest;
	private Rotation _rightRest;
	private Rotation _leftFlapRest;
	private Rotation _rightFlapRest;
	private Rotation _leftAileronRest;
	private Rotation _rightAileronRest;
	private Vector3 _leftFlapAxis;
	private Vector3 _rightFlapAxis;
	private Vector3 _leftAileronAxis;
	private Vector3 _rightAileronAxis;
	private Rotation _hatchRest;
	private Vector3 _recoilRest;
	private Vector3 _gearRest;
	private float _gear;
	private float _phase;
	private float _lowerPhase;
	private readonly float[] _propPhase = new float[8];
	// Slots 0/1 ailerons, 2/3 flaps, 4/5 elevators or canards, 6 rudder.
	private readonly ModelRenderer[] _controlMeshes = new ModelRenderer[7];
	private int _lastControls;
	private Vector3 _lastLegs, _lastSurfaces;
	private TimeUntil _idleIn;
	private bool _sleeping;
	private float _door;
	private float _lastPhase;
	private float _lastDoor;
	private float _lastLeft;
	private float _lastRight;
	private float _lastFlap;
	private float _lastAileron;
	private float _lastRecoil;
	private float _lastHatch;
	private float _lastGear;
	private bool _refresh = true;
	private bool _distant;
	private TimeUntil _distanceIn;
	private TimeUntil _sampleIn;
	protected override void OnEnabled()
	{
		_refresh = true;
		_distanceIn = 0f;
		_sampleIn = 0f;
		// Re-enabling must not integrate the whole disabled interval as wheel roll.
		_lastWheelPosition = WorldPosition;
	}
	protected override void OnStart()
	{
		_craft = GetComponent<AircraftController>( true );
		_lastWheelPosition = WorldPosition;
		if ( UpperRotor.IsValid() ) _upperRest = UpperRotor.LocalRotation;
		if ( LowerRotor.IsValid() ) _lowerRest = LowerRotor.LocalRotation;
		if ( Door.IsValid() ) { _doorRest = Door.LocalRotation; _doorPosition = Door.LocalPosition; }
		if ( SecondDoor.IsValid() ) { _secondDoorRest = SecondDoor.LocalRotation; _secondDoorPosition = SecondDoor.LocalPosition; }
		if ( LeftSurface.IsValid() ) _leftRest = LeftSurface.LocalRotation;
		if ( RightSurface.IsValid() ) _rightRest = RightSurface.LocalRotation;
		if ( LeftFlap.IsValid() ) _leftFlapRest = LeftFlap.LocalRotation;
		if ( RightFlap.IsValid() ) _rightFlapRest = RightFlap.LocalRotation;
		if ( LeftAileron.IsValid() ) _leftAileronRest = LeftAileron.LocalRotation;
		if ( RightAileron.IsValid() ) _rightAileronRest = RightAileron.LocalRotation;
		_leftFlapAxis = LeftFlapAxis.Normal;
		_rightFlapAxis = RightFlapAxis.Normal;
		_leftAileronAxis = LeftAileronAxis.Normal;
		_rightAileronAxis = RightAileronAxis.Normal;
		if ( BayHatch.IsValid() ) _hatchRest = BayHatch.LocalRotation;
		if ( RecoilMount.IsValid() ) _recoilRest = RecoilMount.LocalPosition;
		if ( Gear.IsValid() ) _gearRest = Gear.LocalPosition;
		BindMovingParts();
		_wheelNodes.Clear();
		_wheelRest.Clear();
		_wheelRadii.Clear();
		_springVelocity.Clear();
		_wheelSpin.Clear();
		_wheelSpeed.Clear();
		if ( SpinWheels && Gear.IsValid() ) CacheWheelPivots( Gear );
	}
	private readonly System.Collections.Generic.List<Vector3> _centers = new();
	private readonly System.Collections.Generic.List<float> _compression = new();
	private readonly GameObject[] _rotors = new GameObject[10];
	private GameObject _covers, _rudder, _leftSlat, _rightSlat;
	private TimeUntil _contactIn;
	private int _seenLoss;
	private readonly System.Collections.Generic.List<BoxCollider> _gearContacts = new();

	private void BindMovingParts()
	{
		_gearContacts.Clear();
		if ( Gear.IsValid() )
			foreach ( var contact in GetComponents<BoxCollider>() )
				if ( !contact.IsTrigger && contact.Center.z < 0f && contact.Scale.z <= 10.1f ) _gearContacts.Add( contact );
		_legs.Clear();
		_wellDoors.Clear();
		_legRest.Clear();
		_legScale.Clear();
		if ( Gear.IsValid() )
			foreach ( var leg in Gear.Children )
				if ( leg.Name.StartsWith( "truck_" ) || leg.Name.StartsWith( "gear_" ) || leg.Name.StartsWith( "strut_" ) )
				{
					_legs.Add( leg );
					_legRest.Add( leg.LocalPosition );
					_legScale.Add( leg.LocalScale );
				}
		_centers.Clear();
		_compression.Clear();
		_rotors[0] = UpperRotor;
		_rotors[1] = LowerRotor;
		_seenLoss = _craft.LostRotors;
		foreach ( var node in GameObject.GetAllObjects( false ) )
		{
			if ( node.Name == "covers" ) _covers = node;
			if ( node.Name.StartsWith( "well_" ) && _craft.Kind == AircraftKind.Bomber )
				_wellDoors.Add( node );
			if ( node.Name == "rudder" ) _rudder = node;
			if ( node.Name == "slat_l" ) _leftSlat = node;
			if ( node.Name == "slat_r" ) _rightSlat = node;
			if ( _craft.Kind == AircraftKind.Bomber && node.Name.StartsWith( "prop_" ) )
				for ( int i = 1; i <= 8; i++ )
					if ( node.Name == $"prop_{i}" ) { _rotors[i+1] = node; break; }
		}
		BindControl( 0, LeftAileron ); BindControl( 1, RightAileron );
		BindControl( 2, LeftFlap ); BindControl( 3, RightFlap );
		BindControl( 4, LeftSurface ); BindControl( 5, RightSurface );
		BindControl( 6, _rudder );
	}

	private void BindControl( int slot, GameObject node )
	{
		_controlMeshes[slot] = node.IsValid() ? node.GetComponent<ModelRenderer>() : null;
	}

	private static Vector2 ClipAxis( float origin, float delta, float half, Vector2 range )
	{
		if ( delta > -.00001f && delta < .00001f ) return origin >= -half && origin <= half ? range : new Vector2( 2f, -1f );
		float first = ((delta > 0f ? -half : half) - origin) / delta;
		float last = ((delta > 0f ? half : -half) - origin) / delta;
		return new Vector2( first > range.x ? first : range.x, last < range.y ? last : range.y );
	}

	internal Vector2 TraceControls( Vector3 from, Vector3 segment )
	{
		float best = 2f;
		int slot = -1;
		for ( int i = 0; i < _controlMeshes.Length; i++ )
		{
			var mesh = _controlMeshes[i];
			if ( !mesh.IsValid() || !mesh.Active || !mesh.Model.IsValid() || mesh.Model.IsError ) continue;
			var b = mesh.Model.Bounds;
			var scale = mesh.WorldScale;
			var inverse = mesh.WorldRotation.Inverse;
			var a = inverse * (from - mesh.WorldPosition) - b.Center * scale;
			var d = inverse * segment;
			var h = b.Size * scale.Abs() * .5f + new Vector3( 1f, 1f, 1f );
			var range = ClipAxis( a.x, d.x, h.x, new Vector2( 0f, 1f ) );
			if ( range.x > range.y ) continue;
			range = ClipAxis( a.y, d.y, h.y, range );
			if ( range.x > range.y ) continue;
			range = ClipAxis( a.z, d.z, h.z, range );
			if ( range.x > range.y || range.x >= best ) continue;
			best = range.x;
			slot = i;
		}
		return new Vector2( best, slot );
	}

	// Work in the deflected mesh's own space. No new solid colliders or per-frame traces.
	internal int ControlAt( Vector3 point )
	{
		float nearest = 999f;
		int hit = -1;
		for ( int i = 0; i < _controlMeshes.Length; i++ )
		{
			var mesh = _controlMeshes[i];
			if ( !mesh.IsValid() || !mesh.Active || !mesh.Model.IsValid() || mesh.Model.IsError ) continue;
			var b = mesh.Model.Bounds;
			var pos = mesh.WorldRotation.Inverse * (point - mesh.WorldPosition);
			var delta = (pos - b.Center * mesh.WorldScale).Abs();
			var half = b.Size * mesh.WorldScale.Abs() * .5f + new Vector3( 3f, 3f, 3f );
			if ( delta.x > half.x || delta.y > half.y || delta.z > half.z ) continue;
			float score = (delta / half).LengthSquared;
			if ( score < nearest ) { hit = i; nearest = score; }
		}
		return hit;
	}
	private readonly System.Collections.Generic.List<GameObject> _legs = new();
	private readonly System.Collections.Generic.List<GameObject> _wellDoors = new();
	private readonly System.Collections.Generic.List<Vector3> _legRest = new();
	private readonly System.Collections.Generic.List<Vector3> _legScale = new();
	private float _rotorSpeed;
	private float _landing;
	private float _bank;
	private int Station( string name )
	{
		if ( name.Contains( "nose" ) || name.Contains( "front" ) ) return 0;
		return name.StartsWith( "wheel_l" ) || name.StartsWith( "truck_l" ) || name.StartsWith( "gear_l" ) || name.StartsWith( "strut_l" ) ? 1 : 2;
	}
	private Vector3 Hinge( int station )
	{
		var side = station == 1 ? 1f : -1f;
		bool nose = station == 0;
		return _craft.Kind switch
		{
			AircraftKind.Fighter1 => nose ? new Vector3( 154, 0, 73 ) : new Vector3( -92, 24 * side, 72 ),
			AircraftKind.Fighter2 => nose ? new Vector3( 137, 0, 61 ) : new Vector3( -46, 48 * side, 54 ),
			AircraftKind.Fighter3 => nose ? new Vector3( 98, 0, 107 ) : new Vector3( -129, 94 * side, 112 ),
			AircraftKind.Ka50 => nose ? new Vector3( 201, -3, 41 ) : new Vector3( 42, 24 * side, 44 ),
			_ => nose ? new Vector3( 732, 0, 142 ) : new Vector3( 159, 247 * side, 149 )
		};
	}
	// The upper hinge is fixed to the airframe. Counter-rotate each bogie
	// about its axle carrier as the strut swings aft into the fairing.
	private Vector3 TruckPosition( int station, Vector3 rest, float travel, Rotation fold )
	{
		var pivot = Hinge( station );
		var center = new Vector3( 119f, pivot.y, 37f );
		return pivot + fold * (center - pivot + Vector3.Up * travel) + rest - center;
	}
	private float Stroke( int station )
	{
		// Telescope the lower section as it turns past the lip of the bay.
		float phase = MathX.Clamp( (_gear - .24f) / .52f, 0f, 1f );
		return (station == 0 ? 24f : 38f) * phase * phase * (3f - 2f * phase);
	}
	private Rotation Fold( int station )
	{
		if ( FixedGear || !ModularGear ) return Rotation.Identity;
		var t = _gear * _gear * (3f - 2f * _gear);
		if ( _craft.Kind == AircraftKind.Bomber ) {
			var late = MathX.Clamp( (_gear - (station == 1 ? .035f : .07f)) / .735f, 0f, 1f );
			return Rotation.FromPitch( (station == 0 ? 83.3f : 72.6f) * late * late * (3f - 2f * late) );
		}
		if ( station == 0 ) return Rotation.FromPitch( 87f * t );
		if ( _craft.Kind == AircraftKind.Ka50 ) return Rotation.FromPitch( 84f * t );
		return Rotation.FromRoll( (station == 1 ? -84f : 84f) * t );
	}
	// Rigid tire boxes are end stops. Each wheel samples the road independently.
	private readonly System.Collections.Generic.List<float> _springVelocity = new();
	private readonly System.Collections.Generic.List<float> _wheelSpin = new();
	private readonly System.Collections.Generic.List<float> _wheelSpeed = new();
	private float _rollStep;
	private float _sampleTime;
	private float _wheelDt;

	private Vector3 _incoming;
	private bool _descent;
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_craft.IsValid() || !_craft.Damage.IsValid() || !_craft.Body.IsValid() || !_craft.Body.MotionEnabled ||
			!Gear.IsValid() || _gear > .02f || _wheelNodes.Count == 0 || WorldRotation.Up.z < .55f || _craft.Damage.Destroyed )
		{
			_descent = false;
			return;
		}
		var body = _craft.Body;
		if ( body.Sleeping ) { _descent = false; return; }
		// Native impact callbacks may see only the post-solver speed on a hard landing.
		// Require both a rapid arrest of descent and a real surface at a wheel.
		var before = _incoming;
		bool arrest = _descent && body.Velocity.z - before.z > 130f;
		_incoming = body.Velocity;
		_descent = _incoming.z < -270f;
		if ( !arrest && _craft.Altitude > 6f ) return;
		float strongest = 270f, nearest = 999f;
		Vector3 contact = Vector3.Zero;
		var up = WorldRotation.Up;
		var gravity = Scene.PhysicsWorld.Gravity.Length;
		for ( int i = 0; i < _wheelNodes.Count; i++ )
		{
			float hp = _craft.Damage.EffectiveGear( _craft.Damage.GearIndex( _centers[i] ) );
			if ( hp <= .02f ) continue;
			var center = Gear.WorldPosition + Gear.WorldRotation * _centers[i];
			var r = _wheelRadii[i];
			var stroke = r * (_craft.Kind == AircraftKind.Fighter3 ? .33f : .38f);
			var hit = Scene.Trace.Ray( center, center - up * (r + (arrest ? 10f : 1f)) )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
			if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < .55f ) continue;
			if ( arrest )
			{
				float closing = -Vector3.Dot( before, hit.Normal );
				if ( closing > 270f && hit.Distance - r < nearest ) { strongest = closing; nearest = hit.Distance - r; contact = hit.EndPosition; }
			}
			var depth = r - hit.Distance;
			if ( depth <= 0f ) continue;
			// A pitched fuselage must not turn suspension pressure into thrust.
			var pointVelocity = body.GetVelocityAtPoint( hit.EndPosition );
			var speed = Vector3.Dot( pointVelocity, hit.Normal );
			var force = MathX.Clamp( gravity * depth / (stroke * .74f) - speed * 18f, 0f, 4f * gravity );
			var tangent = pointVelocity - hit.Normal * speed;
			var sideways = WorldRotation.Left * Vector3.Dot( tangent, WorldRotation.Left );
			var friction = tangent * (!_craft.EngineOn && _craft.Spool < .01f ? 5f : .012f) + sideways * 3f;
			var grip = MathX.Clamp( force * .65f / (friction.Length + .001f), 0f, 1f );
			body.ApplyForceAt( hit.EndPosition, (hit.Normal * force - friction * grip) * (hp * _craft.Damage.CurrentMass / _wheelNodes.Count) );
		}
		if ( strongest > 270f && !_craft.Damage.Destroyed ) _craft.Damage.ApplyImpact( strongest, contact );
	}

	private void MoveWheels()
	{
		WheelSupported = false;
		if ( !Gear.IsValid() || _gear > .99f || _wheelNodes.Count != _centers.Count ) return;
		for ( int i = 0; i < _wheelNodes.Count; i++ )
		{
			var wheel = _wheelNodes[i];
			if ( !wheel.IsValid() ) continue;
			float support = _craft.Damage.IsValid() ? _craft.Damage.EffectiveGear( _craft.Damage.GearIndex( _centers[i] ) ) : 1f;
			var travel = 0f;
			bool touching = false;
			if ( _gear < .02f && (_craft.Grounded || _craft.Altitude < 5f) )
			{
				var r = _wheelRadii[i];
				var up = WorldRotation.Up;
				var center = Gear.WorldPosition + Gear.WorldRotation * _centers[i];
				var hit = Scene.Trace.Ray( center + up * r, center - up * (r + 4f) )
					.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger", "satellite_fx" ).Run();
				if ( hit.Hit && !hit.StartedSolid && hit.Normal.z > .5f )
				{
					if ( support > .02f && hit.Distance <= r * 2f + 1f ) touching = WheelSupported = true;
					travel = MathX.Clamp( r * 2f - hit.Distance, 0f, r * .42f );
				}
			}
			travel += (_wheelRadii[i] * .42f - travel) * (1f - support);
			// Analytic damped spring, stable across low frame rates and distant sampling.
			var dt = _wheelDt;
			// Extend the unloaded oleo gradually after lift-off.
			float k = travel > _compression[i] ? 21f : (_craft.Configuration.Rotorcraft ? 4.7f : 6.8f);
			float error = _compression[i] - travel;
			float velocity = _springVelocity[i] + k * error;
			float decay = MathX.ExponentialDecay( 1f, 0f, .6931472f / k, dt );
			var next = MathX.Clamp( travel + (error + velocity * dt) * decay, 0f, _wheelRadii[i] * .42f );
			// Limit penetration on a hard landing without resetting rebound velocity.
			var clearance = _wheelRadii[i] * .012f;
			_compression[i] = next < travel - clearance ? travel - clearance : next;
			_springVelocity[i] = (_springVelocity[i] - k * velocity * dt) * decay;
			if ( touching && dt > 0f ) _wheelSpeed[i] = _rollStep / dt;
			else _wheelSpeed[i] *= MathX.ExponentialDecay( 1f, 0f, .52f, dt );
			_wheelSpin[i] = (_wheelSpin[i] + _wheelSpeed[i] * dt / _wheelRadii[i] * 57.29578f) % 360f;
			var station = Station( wheel.Name );
			var pivot = Hinge( station );
			var fold = Fold( station );
			bool articulated = station != 0 && _craft.Kind == AircraftKind.Bomber;
			var travelWheel = _compression[i] + (_craft.Kind == AircraftKind.Bomber ? Stroke( station ) : 0f);
			wheel.LocalPosition = articulated ? TruckPosition( station, _centers[i], travelWheel, fold ) : pivot + fold * (_centers[i] - pivot + Vector3.Up * travelWheel);
			wheel.LocalRotation = (articulated ? Rotation.Identity : fold) * _wheelRest[i] * Rotation.FromAxis( Vector3.Left, _wheelSpin[i] );
		}
		if ( !ModularGear )
		{
			if ( _craft.Kind != AircraftKind.Ka27M ) return;
			for ( int i = 0; i < _legs.Count; i++ )
			{
				var leg = _legs[i];
				var wheelName = leg.Name.Replace( "strut_", "wheel_" );
				for ( int j = 0; j < _wheelNodes.Count; j++ )
				{
					if ( _wheelNodes[j].Name != wheelName ) continue;
					float top = Station( leg.Name ) == 0 ? 20f : 24f;
					float ratio = _compression[j] / (top - _centers[j].z);
					leg.LocalPosition = Vector3.Up * (top * ratio);
					leg.LocalScale = _legScale[i].WithZ( 1f - ratio );
				}
			}
			return;
		}
		for ( int i = 0; i < _legs.Count; i++ )
		{
			var leg = _legs[i];
			var station = Station( leg.Name );
			var pivot = Hinge( station );
			var fold = Fold( station );
			float front = 0f, rear = 0f;
			bool bogie = false;
			for ( int j = 0; j < _wheelNodes.Count; j++ )
			{
				if ( Station( _wheelNodes[j].Name ) != station ) continue;
				if ( _wheelNodes[j].Name.EndsWith( "_aft" ) ) { rear = _compression[j]; bogie = true; }
				else front = _compression[j];
			}
			var travel = bogie ? (front + rear) * .5f : front;
			if ( _craft.Kind == AircraftKind.Bomber ) travel += Stroke( station );
			var offset = _legRest[i] - pivot;
			bool truck = leg.Name.StartsWith( "truck_" );
			if ( truck || leg.Name.EndsWith( "_slide" ) )
				offset += Vector3.Up * travel;
			else if ( leg.Tags.Has( "oleo" ) )
			{
				// Only the exposed shaft shortens. Keep the sleeve fixed and translate the axle rigidly.
				var mesh = leg.GetComponent<ModelRenderer>();
				if ( mesh.IsValid() && mesh.Model.IsValid() && !mesh.Model.IsError )
				{
					var bounds = mesh.Model.Bounds;
					float stroke = bounds.Size.z * _legScale[i].z;
					float ratio = stroke > .1f ? MathX.Clamp( travel / stroke, 0f, .85f ) : 0f;
					offset += Vector3.Up * (bounds.Maxs.z * _legScale[i].z * ratio);
					leg.LocalScale = _legScale[i].WithZ( _legScale[i].z * (1f - ratio) );
				}
			}
			if ( truck && station != 0 && _craft.Kind == AircraftKind.Bomber )
			{
				leg.LocalPosition = TruckPosition( station, _legRest[i], travel, fold );
				leg.LocalRotation = Rotation.FromPitch( (rear - front) * .885f );
				continue;
			}
			leg.LocalPosition = pivot + fold * offset;
			leg.LocalRotation = truck ? fold * Rotation.FromPitch( (rear - front) * .885f ) : fold;
		}
	}

	internal Vector3 HubCenter( int i ) => WorldRotation.Inverse * (_rotors[i].WorldPosition - WorldPosition);
	internal int HubAt( Vector3 point )
	{
		if ( !_craft.IsValid() ) return -1;
		bool prop = _craft.Kind == AircraftKind.Bomber;
		if ( !prop && !_craft.Configuration.Rotorcraft ) return -1;
		int best = -1;
		float distance = 23f * 23f;
		for ( int i = prop ? 2 : 0; i < (prop ? 10 : 2); i++ )
		{
			if ( !_rotors[i].IsValid() || (_craft.LostRotors & (1 << i)) != 0 ) continue;
			float d = (_rotors[i].WorldPosition - point).LengthSquared;
			if ( d < distance ) { distance = d; best = i; }
		}
		return best;
	}

	// The second mesh contains the spinner. Its origin is ahead of the actual blades.
	private static float BladeOffset( int i ) => i >= 2 && i % 2 == 1 ? -16.5f : 0f;
	private float Drive( int i ) => !_craft.Damage.IsValid() ? 1f :
		i >= 2 ? _craft.Damage.PropDrive( i ) : _craft.Damage.RotorStrength( i );

	// Test the portion of a shell's path in front of the first opaque surface.
	// Rotors need no physical disc collider that could push away players or walls.
	public float TraceRotor( Vector3 from, Vector3 to, int index )
	{
		if ( index < 0 || index >= _rotors.Length || !_craft.IsValid() || !_rotors[index].IsValid() || (_craft.LostRotors & (1 << index)) != 0 ) return 2f;
		var hub = _rotors[index];
		var inv = hub.WorldRotation.Inverse;
		var origin = hub.WorldPosition + hub.WorldRotation.Forward * BladeOffset( index );
		var a = inv * (from - origin);
		var b = inv * (to - origin);
		bool prop = index >= 2;
		float radius = prop ? 109f : index == 1 && TailRadius > 0f ? TailRadius : MainRadius > 0f ? MainRadius : 303f;
		var delta = b - a;
		// Clip the segment in rotor space first. Sampling the full length skips
		// narrow blades when a long ray runs almost parallel to the disc.
		var span = ClipAxis( prop ? a.x : a.z, prop ? delta.x : delta.z, 4f, new Vector2( 0f, 1f ) );
		if ( span.x > span.y ) return 2f;
		span = ClipAxis( a.y, delta.y, radius, span );
		if ( span.x > span.y ) return 2f;
		span = ClipAxis( prop ? a.z : a.x, prop ? delta.z : delta.x, radius, span );
		if ( span.x > span.y ) return 2f;
		if ( _rotorSpeed * Drive( index ) > .45f ) return DiscEntry( a, delta, span, radius );
		float best = DiscEntry( a, delta, span, 18f );
		if ( best <= span.x ) return best;
		int blades = prop ? 4 : MainBlades > 0 ? (int)MathX.Clamp( index == 1 ? TailBlades : MainBlades, 2, 8 ) : 3;
		for ( int blade = 0; blade < blades; blade++ )
		{
			var radial = BladeDirection( index, blade, blades );
			var side = prop ? new Vector3( 0f, -radial.z, radial.y ) : new Vector3( -radial.y, radial.x, 0f );
			var range = ClipAxis( Vector3.Dot( a, side ), Vector3.Dot( delta, side ), 12f, span );
			if ( range.x > range.y || range.x >= best ) continue;
			range = ClipAxis( Vector3.Dot( a, radial ) - radius * .5f, Vector3.Dot( delta, radial ), radius * .5f, range );
			if ( range.x > range.y || range.x >= best ) continue;
			float hit = DiscEntry( a, delta, range, radius );
			if ( hit < best ) best = hit;
		}
		return best;
	}

	private static float DiscEntry( Vector3 a, Vector3 delta, Vector2 span, float radius )
	{
		float r2 = radius * radius;
		if ( (a + delta * span.x).LengthSquared <= r2 ) return span.x;
		float length2 = delta.LengthSquared;
		if ( length2 < .00001f ) return 2f;
		float near = MathX.Clamp( -Vector3.Dot( a, delta ) / length2, span.x, span.y );
		if ( (a + delta * near).LengthSquared > r2 ) return 2f;
		// Only grazing segments need refinement. The interval is already
		// bounded by the rotor's dimensions, independent of shot distance.
		float lo = span.x;
		for ( int i = 0; i < 12; i++ )
		{
			float mid = (lo + near) * .5f;
			if ( (a + delta * mid).LengthSquared <= r2 ) near = mid;
			else lo = mid;
		}
		return near;
	}

	private Vector3 BladeDirection( int i, int blade, int blades )
	{
		float angle = blade * 360f / blades;
		if ( i >= 2 ) return Rotation.FromRoll( angle ).Up;
		if ( MainBlades > 0 )
		{
			if ( i == 1 && blades == 4 && TailBladeGap > 0f && blade % 2 == 1 ) angle += TailBladeGap - 90f;
			angle += i == 1 ? TailBladeOffset : MainBladeOffset;
		}
		else angle += _craft.Kind == AircraftKind.Ka27M ? (i == 0 ? 28f : 90f) : (i == 0 ? 0f : 60f);
		return Rotation.FromYaw( angle ).Forward;
	}


	private void SpinAssemblies()
	{
		bool probe = Networking.IsHost && _rotorSpeed > .15f && (float)_contactIn <= 0f;
		if ( probe ) _contactIn = .055f;
		for ( int i = 0; i < _rotors.Length; i++ )
		{
			var hub = _rotors[i];
			if ( !hub.IsValid() ) continue;
			int bit = 1 << i;
			bool prop = i >= 2;
			if ( prop && (_rotorSpeed > 0f || _refresh) && (_craft.LostRotors & bit) == 0 )
				hub.LocalRotation = Rotation.FromRoll( (i % 2 == 0 ? 1f : -1f) * _propPhase[i-2] );
			if ( probe && (_craft.LostRotors & bit) == 0 && _rotorSpeed * Drive( i ) > .15f )
			{
				var origin = hub.WorldPosition + hub.WorldRotation.Forward * BladeOffset( i );
				float radius = prop ? 109f : i == 1 && TailRadius > 0f ? TailRadius : MainRadius > 0f ? MainRadius : 303f;
				int blades = prop ? 4 : MainBlades > 0 ? (int)MathX.Clamp( i == 1 ? TailBlades : MainBlades, 2, 8 ) : 3;
				for ( int blade = 0; blade < blades; blade++ )
				{
					var radial = hub.WorldRotation * BladeDirection( i, blade, blades );
					var contact = Scene.Trace.Sphere( 2f, origin + radial * (prop ? 20f : radius * .215f), origin + radial * radius )
						.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx", "sky" ).Run();
					if ( !contact.Hit ) continue;
					if ( _craft.Damage.IsValid() ) _craft.Damage.RotorContact( i, contact.EndPosition );
					else _craft.LostRotors |= bit;
					break;
				}
			}
			bool missing = (_craft.LostRotors & bit) != 0;
			if ( missing && (_seenLoss & bit) == 0 && !_distant && _craft.Damage.IsValid() && !_craft.Damage.Destroyed )
			{
				if ( prop )
				{
					for ( int blade = 0; blade < 4; blade++ )
					{
						int slot = i % 2 * 4 + blade;
						var model = Model.Load( "Aircraft/pack18/tu/loose_prop" + slot + ".vmdl" );
						ReleasePart( hub, model, PropCenters[slot], i );
					}
				}
				else ReleaseBlades( i );
			}
			if ( hub.Enabled == missing ) hub.Enabled = !missing;
		}
		_seenLoss = _craft.LostRotors;
	}

	private static readonly Vector3[] PropCenters = new Vector3[]
	{
		new Vector3( -0.35f, -0.00f, 60.55f ),
		new Vector3( -0.35f, 61.37f, -0.00f ),
		new Vector3( -0.35f, -0.00f, -60.55f ),
		new Vector3( -0.35f, -61.37f, -0.00f ),
		new Vector3( -16.50f, 0.00f, 61.81f ),
		new Vector3( -16.50f, 61.89f, -0.00f ),
		new Vector3( -16.50f, 0.00f, -61.81f ),
		new Vector3( -16.50f, -61.89f, -0.00f ),
	};

	internal void ScatterRotors( int lost )
	{
		if ( !_craft.IsValid() || !_craft.Configuration.Rotorcraft ) return;
		for ( int i = 0; i < 2; ++i )
			if ( (lost & (1 << i)) == 0 ) ReleaseBlades( i );
	}

	private void ReleaseBlades( int index )
	{
		var hub = _rotors[index];
		if ( !hub.IsValid() ) return;
		if ( MainRadius > 0f )
		{
			var mesh = hub.GetComponent<ModelRenderer>();
			if ( mesh.IsValid() ) ReleasePart( hub, mesh.Model, Vector3.Zero, index );
			return;
		}
		bool naval = _craft.Kind == AircraftKind.Ka27M;
		string folder = naval ? "Aircraft/q04_review/ka27m/" : "Aircraft/pack18/ka/";
		string prefix = index == 0 ? "loose_upper" : "loose_lower";
		for ( int j = 0; j < 3; j++ )
		{
			var model = Model.Load( folder + prefix + j + ".vmdl" );
			var offset = (index * 3 + j) switch
			{
				0 => naval ? new Vector3(148,76,-2) : new Vector3(176,3,-2),
				1 => naval ? new Vector3(-139,91,-2) : new Vector3(-91,146,8),
				2 => naval ? new Vector3(-9,-165,-2) : new Vector3(-77,-153,8),
				3 => naval ? new Vector3(2,166,-2) : new Vector3(91,146,-11),
				4 => naval ? new Vector3(-145,-81,-2) : new Vector3(-176,3,-1),
				_ => naval ? new Vector3(142,-86,-2) : new Vector3(81,-157,-11)
			};
			ReleasePart( hub, model, offset, index );
		}
	}

	private void ReleasePart( GameObject hub, Model model, Vector3 offset, int index )
	{
		if ( !model.IsValid() || model.IsError ) return;
		var piece = new GameObject( true, "Detached rotor" );
		piece.NetworkMode = NetworkMode.Never;
		piece.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		piece.WorldPosition = hub.WorldPosition + hub.WorldRotation * offset;
		piece.WorldRotation = hub.WorldRotation;
		piece.WorldScale = hub.WorldScale;
		piece.Components.Create<ModelRenderer>().Model = model;
		var flight = piece.Components.Create<AircraftLooseRotor>();
		float spin = MathX.Clamp( _rotorSpeed, 0f, 1f ) * (index % 2 == 0 ? 1f : -1f);
		flight.Source = GameObject;
		flight.Axis = index >= 2 ? Vector3.Forward : Vector3.Up;
		flight.Spin = spin * 950f;
		flight.Arm = offset.LengthSquared < 1f ? Vector3.Zero : offset.Normal * (index >= 2 ? 43f : 119f);
		flight.Drift = _craft.Velocity + hub.WorldRotation * Vector3.Cross( flight.Axis, offset ) * (spin * 6f);
		if ( _craft.Damage.IsValid() && _craft.Damage.Falling && offset.LengthSquared < 1f )
		{
			flight.Drift += hub.WorldRotation.Up * 174f + _craft.WorldRotation.Left * 88f;
			flight.Axis = new Vector3( .18f, .22f, 1f ).Normal;
		}
		if ( _craft.Damage.IsValid() && _craft.Damage.Destroyed )
		{
			flight.Drift += hub.WorldRotation * offset.Normal * 300f + Vector3.Up * 275f;
		}
	}

	private void CacheWheelPivots( GameObject parent )
	{
		foreach ( var child in parent.Children )
		{
			if ( child.Name.StartsWith( "wheel_", System.StringComparison.OrdinalIgnoreCase ) )
			{
				var renderer = child.GetComponent<ModelRenderer>();
				if ( renderer.IsValid() && renderer.Model.IsValid() && !renderer.Model.IsError )
				{
					var size = renderer.Model.Bounds.Size;
					// Wheels rotate around local Y. A wide hub is not part of the diameter.
					var radius = (size.x > size.z ? size.x : size.z) * .5f;
					if ( radius > .1f )
					{
						_centers.Add( child.LocalPosition );
						_compression.Add( 0f );
						_wheelNodes.Add( child );
						_wheelRest.Add( child.LocalRotation );
						_wheelRadii.Add( radius );
						_springVelocity.Add( 0f );
						_wheelSpin.Add( 0f );
						_wheelSpeed.Add( 0f );
					}
				}
			}
			CacheWheelPivots( child );
		}
	}
	protected override void OnUpdate()
	{
		if ( !_craft.IsValid() || !Game.IsPlaying ) return;
		var damage = _craft.Damage;
		bool gearChanged = damage.IsValid() && _lastLegs != damage.Legs;
		int controlWear = damage.IsValid() ? damage.ControlWear : 0;
		if ( _lastControls != controlWear ) { _lastControls = controlWear; _refresh = true; }
		bool idle = _craft.Body.IsValid() && _craft.Body.Sleeping && !_craft.EngineOn && _rotorSpeed < .001f &&
			_craft.Spool < .001f && !_craft.DoorOpen && _door < .001f && !_craft.GearUp && _gear <= .001f &&
			_seenLoss == _craft.LostRotors && !gearChanged && !_refresh && damage.IsValid() && !damage.Destroyed;
		if ( idle && _sleeping && (float)_idleIn > 0f ) return;
		_sleeping = idle;
		if ( idle ) _idleIn = .18f;
		UpdateInstruments();
		// Advance the small animation state every frame even when distant writes are throttled.
		// Returning to a nearby camera therefore keeps rotor phase and door/gear easing continuous.
		_rotorSpeed = Ease( _rotorSpeed, _craft.Spool, MathX.Clamp( Time.Delta * 4f, 0f, 1f ) );
		float rotorStep = Time.Delta * _rotorSpeed * (RotorRate > 0f ? RotorRate : 1380f);
		float main = damage.IsValid() ? damage.RotorStrength( 0 ) : 1f;
		float aux = damage.IsValid() ? damage.RotorStrength( 1 ) : 1f;
		_phase = (_phase + rotorStep * main) % 360f;
		_lowerPhase = (_lowerPhase + rotorStep * aux) % 360f;
		_tailPhase = (_tailPhase + rotorStep * TailRatio * aux) % 360f;
		if ( _craft.Kind == AircraftKind.Bomber && rotorStep > 0f )
			for ( int i = 0; i < 8; i++ )
				_propPhase[i] = (_propPhase[i] + rotorStep * Drive( i + 2 )) % 360f;
		_door = Ease( _door, _craft.DoorOpen ? 1f : 0f, MathX.Clamp( Time.Delta * 3f, 0f, 1f ) );
		_sampleTime += Time.Delta;
		var retract = !FixedGear && _craft.GearUp ? 1f : 0f;
		if ( SpinWheels && _gear < .02f && _craft.Grounded && Gear.IsValid() )
		{
			// Roll on real travel instead of the synced velocity sample, which lags a hard stop.
			var position = WorldPosition;
			if ( float.IsFinite( position.x ) && float.IsFinite( position.y ) && float.IsFinite( position.z ) )
			{
				var step = position - _lastWheelPosition;
				_lastWheelPosition = position;
				// A step larger than the aircraft could roll this frame is spawn depenetration,
				// a network correction or a teleport, not wheel travel. A load hitch must not
				// widen the window, so the time term is capped like the rest of the project.
				var top = _craft.Configuration.MaxSpeed > 300f ? _craft.Configuration.MaxSpeed : 300f;
				var span = Time.Delta < .1f ? Time.Delta : .1f;
				var limit = top * span * 2f + 32f;
				if ( step.LengthSquared < limit * limit )
				{
					var localStep = _craft.WorldRotation.Inverse * step;
					_rollStep += localStep.x;
				}
			}
		}
		else _lastWheelPosition = WorldPosition;
		if ( SweepPort.IsValid() && SweepStarboard.IsValid() )
		{
			var target = _craft.Grounded ? 0f : MathX.Clamp( (_craft.Airspeed / _craft.Configuration.MaxSpeed - .35f) * 80f, 0f, 40f );
			SweepDegrees += MathX.Clamp( target - SweepDegrees, -Time.Delta * 12f, Time.Delta * 12f );
		}
		var gearStep = Time.Delta * (_craft.Kind == AircraftKind.Bomber ? .285f : .53f);
		_gear += MathX.Clamp( retract - _gear, -gearStep, gearStep );
		var camera = Scene.Camera;
		var nearCamera = camera.IsValid() && (camera.WorldPosition - WorldPosition).LengthSquared <= (_craft.Damage.IsValid() && _craft.Damage.Falling ? 18000f * 18000f : 8000f * 8000f);
		var wasDistant = _distant;
		if ( nearCamera ) _distant = false;
		else if ( (float)_distanceIn <= 0f )
		{
			_distanceIn = .25f;
			// Native GetOccupant includes passengers. Occupancy restores full rate at this check;
			// a local rider's nearby camera restores it immediately above.
			_distant = !_craft.GetOccupant().IsValid();
		}
		if ( wasDistant && !_distant ) _refresh = true;
		// Collider changes must not wait for a distant animation sample.
		bool gearEdge = (_gear < .35f) != (_lastGear < .35f);
		if ( _distant && !_refresh && !gearChanged && !gearEdge && _seenLoss == _craft.LostRotors && (float)_sampleIn > 0f ) return;
		_sampleIn = _distant ? .1f : 0f;
		if ( SweepPort.IsValid() && SweepStarboard.IsValid() && Changed( SweepDegrees, _renderedSweep, .01f ) )
		{
			SweepPort.LocalRotation = Rotation.FromYaw( SweepDegrees );
			SweepStarboard.LocalRotation = Rotation.FromYaw( -SweepDegrees );
			_renderedSweep = SweepDegrees;
		}
		if ( Changed( _phase, _lastPhase, .01f ) || (main != aux && rotorStep > 0f) )
		{
			if ( UpperRotor.IsValid() ) UpperRotor.LocalRotation = _upperRest * Rotation.FromYaw( _phase );
			if ( LowerRotor.IsValid() ) LowerRotor.LocalRotation = _lowerRest * Rotation.FromYaw( TailRatio > 0f ? -_tailPhase : -_lowerPhase );
			_lastPhase = _phase;
		}
		SpinAssemblies();
		_wheelDt = _sampleTime;
		if ( SpinWheels && _springVelocity.Count == _wheelNodes.Count ) MoveWheels();
		_sampleTime = 0f;
		_rollStep = 0f;
		if ( _covers.IsValid() ) _covers.Enabled = _gear > .98f;
		if ( Changed( _door, _lastDoor, .0001f ) )
		{
			if ( SlidingDoors )
			{
				var slide = _door;
				if ( DoorRelease > 0f )
				{
					// A sliding panel lifts outboard clear of the hull fittings before it travels.
					var lift = DoorRelease * MathX.Clamp( _door * 4f, 0f, 1f );
					var doorSide = _doorPosition.y > .001f ? Vector3.Left : Vector3.Right;
					var secondSide = _secondDoorPosition.y > .001f ? Vector3.Left : Vector3.Right;
					slide = MathX.Clamp( (_door - .25f) / .75f, 0f, 1f );
					if ( Door.IsValid() ) Door.LocalPosition = _doorPosition + Vector3.Forward * ( slide * DoorTravel ) + doorSide * lift;
					if ( SecondDoor.IsValid() ) SecondDoor.LocalPosition = _secondDoorPosition + Vector3.Forward * ( slide * DoorTravel ) + secondSide * lift;
				}
				else
				{
					if ( Door.IsValid() ) Door.LocalPosition = _doorPosition + Vector3.Forward * (_door * DoorTravel);
					if ( SecondDoor.IsValid() ) SecondDoor.LocalPosition = _secondDoorPosition + Vector3.Forward * (_door * DoorTravel);
				}
			}
			else
			{
				var swing = _door;
				if ( DoorRelease > 0f )
				{
					// The glazing must clear its recessed rim before either hinge turns.
					var offset = Vector3.Left * (DoorRelease * MathX.Clamp( _door * 4f, 0f, 1f ));
					if ( Door.IsValid() ) Door.LocalPosition = _doorPosition + offset;
					if ( SecondDoor.IsValid() ) SecondDoor.LocalPosition = _secondDoorPosition - offset;
					swing = MathX.Clamp( (_door - .25f) / .75f, 0f, 1f );
				}
				if ( Door.IsValid() ) Door.LocalRotation = _doorRest * (Door.Name == "glass" ? Rotation.FromPitch( swing * DoorAngle ) : Rotation.FromYaw( swing * DoorAngle ));
				if ( SecondDoor.IsValid() ) SecondDoor.LocalRotation = _secondDoorRest * Rotation.FromYaw( swing * -DoorAngle );
			}
			_lastDoor = _door;
		}
		// Surfaces follow synchronized body motion on remote clients as well as on the host.
		var health = damage.IsValid() ? damage.Sections : new Vector3( 1, 1, 1 );
		if ( health != _lastSurfaces ) { _refresh = true; _lastSurfaces = health; }
		var angular = _craft.WorldRotation.Inverse * (_craft.Body.IsValid() ? _craft.Body.AngularVelocity : Vector3.Zero);
		if ( _rudder.IsValid() ) _rudder.LocalRotation = Rotation.FromYaw( MathX.Clamp( angular.z * -20f * health.z, -24f, 24f ) * Travel( 6 ) );
		if ( _leftSlat.IsValid() ) _leftSlat.LocalRotation = Rotation.FromPitch( (1f - _gear) * 12f );
		if ( _rightSlat.IsValid() ) _rightSlat.LocalRotation = Rotation.FromPitch( (1f - _gear) * 12f );
		var pitch = health.z * MathX.Clamp( angular.y * 20f + _craft.Axes.x * 17f, -22f, 22f );
		var roll = health.z * MathX.Clamp( angular.x * 10f, -22f, 22f );
		var response = 1f - MathX.ExponentialDecay( 1f, 0f, .095f, _wheelDt );
		_landing = Ease( _landing, (1f - _gear) * (1f - MathX.Clamp( _craft.Airspeed / _craft.Configuration.MaxSpeed, 0f, 1f )), response );
		FlapDegrees = MathX.Clamp( 21f * _landing + pitch * .4f, -15f, 30f );
		_bank = Ease( _bank, MathX.Clamp( _craft.Axes.y * 19f + angular.x * 18f, -24f, 24f ), response );
		AileronDegrees = _bank;
		if ( Changed( FlapDegrees, _lastFlap, .01f ) )
		{
			if ( LeftFlap.IsValid() ) LeftFlap.LocalRotation = _leftFlapRest * Rotation.FromAxis( _leftFlapAxis, -FlapDegrees * health.x * Travel( 2 ) );
			if ( RightFlap.IsValid() ) RightFlap.LocalRotation = _rightFlapRest * Rotation.FromAxis( _rightFlapAxis, FlapDegrees * health.y * Travel( 3 ) );
			_lastFlap = FlapDegrees;
		}
		if ( Changed( AileronDegrees, _lastAileron, .01f ) )
		{
			if ( LeftAileron.IsValid() ) LeftAileron.LocalRotation = _leftAileronRest * Rotation.FromAxis( _leftAileronAxis, AileronDegrees * health.x * Travel( 0 ) );
			if ( RightAileron.IsValid() ) RightAileron.LocalRotation = _rightAileronRest * Rotation.FromAxis( _rightAileronAxis, AileronDegrees * health.y * Travel( 1 ) );
			_lastAileron = AileronDegrees;
		}
		if ( Changed( pitch + roll, _lastLeft, .01f ) )
		{
			if ( LeftSurface.IsValid() ) LeftSurface.LocalRotation = _leftRest * Rotation.FromPitch( (pitch + roll) * Travel( 4 ) );
			_lastLeft = pitch + roll;
		}
		if ( Changed( pitch - roll, _lastRight, .01f ) )
		{
			if ( RightSurface.IsValid() ) RightSurface.LocalRotation = _rightRest * Rotation.FromPitch( (pitch - roll) * Travel( 5 ) );
			_lastRight = pitch - roll;
		}
		var ability = _craft.Abilities;
		// Absolute host timestamps resume only the unexpired part of each independent channel.
		// Default zero distance/duration keep a newly created aircraft at rest before its first use.
		var recoil = ability.IsValid() && ability.RecoilDistance > 0f ?
			ability.RecoilDistance * MathX.Clamp( 1f - (Time.Now - ability.LastRecoilAt) / .18f, 0f, 1f ) : 0f;
		if ( Changed( recoil, _lastRecoil, .0001f ) )
		{
			if ( RecoilMount.IsValid() ) RecoilMount.LocalPosition = _recoilRest + Vector3.Backward * recoil;
			_lastRecoil = recoil;
		}
		var hatch = ability.IsValid() && ability.HatchDuration > 0f ?
			MathX.Clamp( 1f - (Time.Now - ability.LastHatchAt) / ability.HatchDuration, 0f, 1f ) : 0f;
		if ( Changed( hatch, _lastHatch, .0001f ) )
		{
			if ( BayHatch.IsValid() ) BayHatch.LocalRotation = _hatchRest * Rotation.FromRoll( hatch * 65f );
			_lastHatch = hatch;
		}
		if ( gearChanged || gearEdge || Changed( _gear, _lastGear, .0001f ) )
		{
			if ( Gear.IsValid() ) Gear.LocalPosition = ModularGear ? _gearRest : _gearRest + Vector3.Up * (_gear * GearTravel);
			if ( _wellDoors.Count > 0 )
			{
				float latch = MathX.Clamp( (_gear - .81f) / .175f, 0f, 1f );
				float angle = 106f * (1f - latch * latch * (3f - 2f * latch));
				foreach ( var leaf in _wellDoors )
					if ( leaf.IsValid() ) leaf.LocalRotation = Rotation.FromRoll( leaf.Name.Contains( "_l" ) ? angle : -angle );
			}
			if ( ModularGear && Gear.IsValid() ) Gear.Enabled = _gear < .985f;
			foreach ( var contact in _gearContacts )
			{
				if ( !contact.IsValid() ) continue;
				bool solid = _gear < .35f && (!damage.IsValid() || damage.EffectiveGear( damage.GearIndex( contact.Center ) ) > .02f);
				if ( contact.Enabled != solid ) contact.Enabled = solid;
			}
			if ( damage.IsValid() ) _lastLegs = damage.Legs;
			_lastGear = _gear;
		}
		_refresh = false;
	}

	private float Travel( int i ) => _lastControls == 0 ? 1f : _craft.Damage.ControlTravel( i );
	private bool Changed( float value, float previous, float tolerance ) => _refresh || value - previous > tolerance || previous - value > tolerance ||
		((value == 0f || value == 1f) && value != previous);
	private static float Ease( float value, float target, float factor )
	{
		var result = value + (target - value) * factor;
		// Finish asymptotic easing exactly so parked doors and gear stop generating tiny transform writes.
		return target - result < .0001f && result - target < .0001f ? target : result;
	}
}

public sealed class AircraftLooseRotor : Component
{
	private ModelRenderer _flame;
	private SatelliteSmokeTrail _trail;
	private float _burnTime;
	private Vector3 _lastSmoke;
	private Vector3 _burnPoint;

	internal void Ignite( float duration, Vector3 localPoint )
	{
		_burnTime = duration;
		_burnPoint = localPoint;
		_lastSmoke = WorldPosition + WorldRotation * localPoint;
		var flame = new GameObject( GameObject, true, "Burning fragment" );
		flame.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_flame = SatelliteFxMesh.AddAirDust( flame );
		// The trail fades independently, including when a panel hits a wall.
		var smoke = new GameObject( true, "Wreck smoke trail" );
		smoke.NetworkMode = NetworkMode.Never;
		smoke.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		smoke.Tags.Add( "satellite_fx" );
		_trail = smoke.AddComponent<SatelliteSmokeTrail>();
		_trail.Configure( new Color( .073f, .061f, .057f, 1.85f ), .82f, 38f, 80f, 16 );
	}

	private void Burn()
	{
		if ( _age >= _burnTime || SatelliteVfxSettings.GetQuality() < 2 )
		{
			if ( _flame.IsValid() ) _flame.GameObject.Destroy();
			_burnTime = 0f;
			return;
		}
		var origin = WorldPosition + WorldRotation * _burnPoint;
		var axis = Drift.LengthSquared > 1f ? Drift.Normal : Vector3.Up;
		if ( _flame.IsValid() )
		{
			float heat = MathX.Clamp( (_burnTime - _age) * 2.8f, 0f, 1f );
			var facing = Rotation.LookAt( axis );
			_flame.WorldRotation = facing;
			_flame.Attributes.Set( "JetForward", axis );
			_flame.Attributes.Set( "JetLeft", facing.Left );
			_flame.Attributes.Set( "PlumeAge", _age * 6f );
			_flame.Attributes.Set( "WreckHeat", heat * .81f );
			SatelliteFxMesh.Smoke( _flame, origin - axis * 23f, new Vector3( 53f, 24f, 24f ), new Vector3( .1f, .06f, .03f ), heat * 2.6f );
		}
		if ( !_trail.IsValid() ) return;
		var delta = origin - _lastSmoke;
		float step = MathX.Clamp( Drift.Length * .047f, 27f, 70f );
		int samples = (int)(delta.Length / step);
		if ( samples < 1 ) return;
		for ( int i = samples > 3 ? samples - 2 : 1; i <= samples; ++i )
			_trail.Emit( _lastSmoke + delta.Normal * (i * step), axis );
		_lastSmoke += delta.Normal * (samples * step);
	}

	public GameObject Source { get; set; }
	public Vector3 Drift { get; set; }
	public Vector3 Axis { get; set; }
	public Vector3 Arm { get; set; }
	public float Spin { get; set; }
	private float _age;
	public bool Heavy { get; set; }
	private int _bounces;
	private Vector3 _normal;
	private bool Contact( Vector3 from, Vector3 to )
	{
		var trace = Scene.Trace.Sphere( 2f, from, to ).WithoutTags( "trigger", "satellite_fx", "player" );
		if ( Source.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Source );
		var hit = trace.Run();
		if ( !hit.Hit ) return false;
		_normal = hit.StartedSolid ? Vector3.Zero : hit.Normal;
		return true;
	}
	protected override void OnUpdate()
	{
		var dt = Time.Delta;
		_age += dt;
		Drift = Drift * MathX.ExponentialDecay( 1f, 0f, .84f, dt ) + Scene.PhysicsWorld.Gravity * dt;
		Spin *= MathX.ExponentialDecay( 1f, 0f, .7f, dt );
		var next = WorldPosition + Drift * dt;
		var rotation = WorldRotation * Rotation.FromAxis( Axis, Spin * dt ) * Rotation.FromPitch( dt * 32f );
		var tip = WorldRotation * Arm;
		var end = rotation * Arm;
		if ( _age > (Heavy ? 6.5f : 4f) ) { GameObject.Destroy(); return; }
		if ( Contact( WorldPosition, next ) ||
			(Arm.LengthSquared > 1f && (Contact( WorldPosition + tip, next + end ) || Contact( WorldPosition - tip, next - end ))) )
		{
			if ( Heavy && _bounces < 3 && _normal.LengthSquared > .5f && Drift.LengthSquared > 3600f )
			{
				float incoming = Vector3.Dot( Drift, _normal );
				Drift = Drift * .56f - _normal * (.83f * incoming);
				Spin *= -.41f;
				WorldPosition += _normal * 3f;
				_bounces++;
				return;
			}
			GameObject.Destroy();
			return;
		}
		WorldPosition = next;
		WorldRotation = rotation;
		if ( _burnTime > 0f ) Burn();
	}
}
