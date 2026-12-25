using Sandbox;

public enum AircraftSubsystemState { Healthy, MinorDamage, SevereDamage, Critical, Failed }

// These are abstract game subsystems. Hit distribution intentionally uses no real aircraft anatomy.
public sealed class AircraftDamageSystem : Component, IDamageable.IEvents
{
	[Property] public Prop DamageReceiver { get; set; }
	[Sync( SyncFlags.FromHost )] public float HullHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float EngineHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float ControlsHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float LiftHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float FuelHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public float AbilityHealth { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public bool Burning { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Destroyed { get; set; }
	[Sync( SyncFlags.FromHost )] public int ImpactSequence { get; set; }
	public float MaxHealth => Craft.IsValid() ? Craft.Configuration.HullDurability : 1050f;
	public float Health => HullHealth * MaxHealth;
	public float EngineEfficiency => Destroyed ? 0f : Efficiency( EngineHealth ) * AvailablePower;
	public float ControlEfficiency => Destroyed ? .04f : Efficiency( ControlsHealth );
	public float LiftEfficiency => Destroyed ? .08f : Efficiency( LiftHealth );
	public float AbilityEfficiency => Destroyed ? 0f : Efficiency( AbilityHealth );
	public float FuelLeak => FuelHealth < .7f ? (.7f - FuelHealth) * .025f : 0f;
	public string Warning => Destroyed ? "AIRFRAME LOST" : Falling ? (Loss == 1 ? "TAIL LOST" : Loss == 2 ? "LEFT WING LOST" : Loss == 3 ? "RIGHT WING LOST" : "ROTOR LOST") : Burning ? "FIRE" :
		AvailablePower < .85f ? "ENGINE POWER LOSS" : Legs.x < .45f || Legs.y < .45f || Legs.z < .45f ? "GEAR DAMAGE" :
		Sections.z < .65f ? "TAIL DAMAGE" : Sections.x < .65f || Sections.y < .65f ? "WING DAMAGE" :
		EngineHealth < .22f ? "ENGINE FAILURE" : LiftHealth < .22f ? "LIFT FAILURE" :
		ControlsHealth < .22f ? "CONTROL FAILURE" : FuelHealth < .4f ? "FUEL LEAK" :
		AbilityHealth < .22f ? "ABILITY FAILURE" : HullHealth < .5f ? "AIRFRAME DAMAGE" : "";
	// Compact readouts fit the existing HUD glass. Index is the motor's physical socket.
	internal string MotorAlert()
	{
		int worst = -1;
		float remaining = .87f;
		for ( int i = 0; i < _motors; i++ )
		{
			float output = Output( i );
			if ( output < remaining ) { remaining = output; worst = i; }
		}
		if ( worst < 0 ) return EngineHealth < .45f ? "ENG FAIL" : "";
		return remaining <= .02f ? $"E{worst+1} OFF" : $"E{worst+1} {remaining * 100f:0}%";
	}
	internal string Alert()
	{
		if ( Burning ) return "FIRE";
		if ( Craft.Kind == AircraftKind.Bomber && PropWear )
		{
			int worst = -1;
			float hp = .86f;
			for ( int i = 2; i < 10; i++ )
			{
				float drive = RotorStrength( i );
				if ( drive < hp ) { worst = i; hp = drive; }
			}
			if ( worst >= 0 ) return hp <= 0f ? $"PROP {worst-1} OUT" : $"P{worst-1} {hp * 100f:0}%";
		}
		if ( RotorStrength( 0 ) < .75f ) return _conventional ? "MAIN ROT" : "TOP ROT";
		if ( RotorStrength( 1 ) < .75f ) return _conventional ? "TAIL ROT" : "LOW ROT";
		if ( Sections.z < .65f ) return "TAIL";
		if ( Sections.x < .65f ) return "L WING";
		if ( Sections.y < .65f ) return "R WING";
		var engine = MotorAlert();
		if ( engine.Length > 0 ) return engine;
		if ( ControlWear != 0 )
		{
			int worst = 0;
			for ( int i = 1; i < 7; i++ )
				if ( ControlTravel( i ) < ControlTravel( worst ) ) worst = i;
			return ControlName( worst );
		}
		return "";
	}
	internal string GearFault()
	{
		if ( Legs.x < .48f ) return _conventional ? "AFT GEAR" : "FWD GEAR";
		if ( Legs.y < .48f ) return "L GEAR";
		if ( Legs.z < .48f ) return "R GEAR";
		return "";
	}
	private AircraftController _craft;
	private AircraftController Craft => _craft.IsValid() ? _craft : _craft = GetComponent<AircraftController>();
	private TimeUntil _impactCooldown;
	// Loss records the first critical failure. Missing tracks independent structural changes.
	// 1 tail, 2/3 port/starboard, 4 rotor or propeller. Only the host chooses a part.
	[Sync( SyncFlags.FromHost )] public int Loss { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Tear { get; set; }
	public bool Falling => Loss != 0 && !Destroyed;
	private string _folder;
	private float _tailCut, _wingCut;
	private ModelRenderer _skin;
	private bool _split;
	private float _fallAge;

	private void IdentifyHull()
	{
		foreach ( var mesh in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( mesh.GameObject.Name != "body" || !mesh.Model.IsValid() ) continue;
			var path = mesh.Model.Name.ToLowerInvariant();
			// Planes in local prefab units, matching the cuts in the source meshes.
			switch ( path )
			{
				case "aircraft/pack18/su/body.vmdl": _tailCut = -264; _wingCut = 92; break;
				case "aircraft/pack18/ra/body.vmdl": _tailCut = -183; _wingCut = 59; break;
				case "aircraft/pack18/fh/body.vmdl": _tailCut = -213; _wingCut = 76; break;
				case "aircraft/pack18/tu/body.vmdl": _tailCut = -512; _wingCut = 128; break;
				case "aircraft/pack18/ka/body.vmdl": _tailCut = -101; _wingCut = 68; break;
				case "aircraft/q04_review/ka27m/body24.vmdl": _tailCut = -122; _wingCut = 0; break;
				case "st_helicopters/hawk/body.vmdl": _tailCut = -139; _wingCut = 0; break;
				case "st_helicopters/huey/body.vmdl": _tailCut = -114; _wingCut = 0; break;
				case "st_helicopters/apache/body.vmdl": _tailCut = -155; _wingCut = 66; break;
				default: continue;
			}
			_skin = mesh;
			_folder = path.Replace( "/body.vmdl", "/fracture/" ).Replace( "/body24.vmdl", "/fracture/" );
			_halfLength = mesh.Model.Bounds.Size.x * .5f;
			_center = (WorldRotation.Inverse * (mesh.WorldTransform.PointToWorld( mesh.Model.Bounds.Center ) - WorldPosition)).x;
			if ( _wingCut > 0 ) _sideLimit = _wingCut * _wingCut;
			return;
		}
	}

	// Normalized reserves are replicated together. x/y are port/starboard, z is the tail.
	[Sync( SyncFlags.FromHost )] public Vector3 Sections { get; set; } = new Vector3( 1, 1, 1 );
	[Sync( SyncFlags.FromHost )] public Vector3 Motors { get; set; } = new Vector3( 1, 1, 1 );
	[Sync( SyncFlags.FromHost )] public float MotorFour { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public Vector3 Legs { get; set; } = new Vector3( 1, 1, 1 );
	[Sync( SyncFlags.FromHost )] public Vector3 Drives { get; set; } = new Vector3( 1, 1, 1 );
	// Each propeller has its own wear byte. Zero is pristine, including old saves.
	[Sync( SyncFlags.FromHost )] public int PortWear { get; set; }
	[Sync( SyncFlags.FromHost )] public int StarboardWear { get; set; }
	private bool PropWear => PortWear != 0 || StarboardWear != 0;
	// Seven control surfaces, four bits each. Unaffected planes send no updates.
	[Sync( SyncFlags.FromHost )] public int ControlWear { get; set; }
	public float ControlTravel( int slot ) => slot < 0 || slot > 6 ? 0f : 1f - ((ControlWear >> (slot * 4)) & 15) / 15f;
	private string ControlName( int i ) => i switch
	{
		0 => "L AIL", 1 => "R AIL", 2 => "L FLAP", 3 => "R FLAP",
		4 => Craft.Kind == AircraftKind.Fighter2 ? "L CANARD" : "L ELEV",
		5 => Craft.Kind == AircraftKind.Fighter2 ? "R CANARD" : "R ELEV",
		_ => "RUDDER"
	};
	// Host keeps sub-step wear, so continuous repairs and small hits survive quantization.
	// Allocate only for aircraft that actually take control or propeller damage.
	private float[] _carry;
	private int Wear( int channel, float hp, int steps )
	{
		_carry ??= new float[15];
		float raw = MathX.Clamp( (1f - hp) * steps + _carry[channel], 0f, steps );
		int rounded = (int)(raw + .5f);
		_carry[channel] = raw - rounded;
		return rounded;
	}
	private void SetTravel( int slot, float remaining )
	{
		int shift = slot * 4;
		int damage = Wear( slot, remaining, 15 );
		ControlWear = (ControlWear & ~(15 << shift)) | (damage << shift);
	}
	[Sync( SyncFlags.FromHost )] public int Missing { get; set; }
	[Property] public int EngineCount { get; set; }
	[Property] public float EngineSpacing { get; set; }
	[Property] public float WingArm { get; set; }
	[Property] public float TailArm { get; set; }
	[Property] public float JointStrength { get; set; }
	[Property] public float WingMassFraction { get; set; }
	[Property] public float TailMassFraction { get; set; }

	private int _motors, _massMask = -1, _lastRotors = -1, _shown;
	private Vector3 _enginePoint, _initialCenter;
	private float _power;
	private Vector3 _priorMotors;
	private float _priorFourth;
	private int _priorLost = -1;
	private int _priorPort, _priorStarboard;
	private float _span, _aft, _rightLimit;
	private bool _conventional, _massReady, _profile;
	private AircraftAnimationBridge _rig;
	private readonly ModelRenderer[] _panels = new ModelRenderer[4];
	private readonly GameObject[] _roots = new GameObject[4];
	private readonly Vector3[] _ports = new Vector3[4];
	private readonly int[] _motorSection = new int[4];
	private readonly System.Collections.Generic.List<BoxCollider> _supports = new();
	private bool _authored;
	public int MotorCount => _motors;
	public bool Detached( int section ) => (Missing & (1 << section)) != 0;
	public bool Unbalanced => Missing != 0 || Craft.LostRotors != 0 || PropWear || ControlWear != 0 || Motors.x < .999f || Motors.y < .999f || Motors.z < .999f || MotorFour < .999f ||
		Sections.x < .999f || Sections.y < .999f || Sections.z < .999f || Drives.x < .999f || Drives.y < .999f;
	public float CurrentMass { get; private set; }
	public Vector3 CurrentInertia { get; private set; }
	public Vector3 Balance { get; private set; }
	public bool TailDrive => _conventional;
	public float Arm => _span;
	public float GearStrength( int station ) => station == 0 ? Legs.x : station == 1 ? Legs.y : Legs.z;
	public float EffectiveGear( int station ) => Craft.Kind == AircraftKind.Bomber && station > 0 && Detached( station + 1 ) ? 0f : GearStrength( station );
	private static float AbsPart( float x ) => x < 0f ? -x : x;
	private static Vector3 Edited( Vector3 v, int k, float value ) =>
		k == 0 ? new Vector3( value, v.y, v.z ) : k == 1 ? new Vector3( v.x, value, v.z ) : new Vector3( v.x, v.y, value );
	private static float Unit( float value ) => MathX.Clamp( value, 0f, 1f );

	private void Layout()
	{
		if ( _profile || !Craft.IsValid() ) return;
		_profile = true;
		_rig = GetComponent<AircraftAnimationBridge>();
		_conventional = _rig.IsValid() && _rig.TailRadius > 0f;
		_enginePoint = new Vector3( -_halfLength * .54f, 28, 24 );
		GameObject[] sockets = null;
		foreach ( var node in GameObject.GetAllObjects( false ) )
		{
			if ( node.Name == "effect_engine" ) _enginePoint = WorldRotation.Inverse * (node.WorldPosition - WorldPosition);
			if ( node.Name.StartsWith( "st_engine_" ) )
			{
				sockets ??= new GameObject[4];
				for ( int i = 0; i < 4; i++ )
					if ( node.Name == $"st_engine_{i+1}" ) sockets[i] = node;
			}
			if ( node.Name == "st_tail" ) _roots[1] = node;
			if ( node.Name == "st_wing_l" ) _roots[2] = node;
			if ( node.Name == "st_wing_r" ) _roots[3] = node;
		}
		_authored = _roots[1].IsValid() || _roots[2].IsValid() || _roots[3].IsValid();
		bool heli = Craft.Configuration.Rotorcraft;
		bool bomber = Craft.Kind == AircraftKind.Bomber;
		_motors = EngineCount > 0 ? (int)MathX.Clamp( EngineCount, 1, 4 ) :
			bomber ? 4 : (_folder == "st_helicopters/huey/fracture/" ? 1 : 2);
		if ( !heli && !bomber && EngineSpacing <= 0f && _folder != null && !_authored )
		{
			if ( Craft.Kind == AircraftKind.Fighter1 ) _enginePoint = new Vector3( -326f, 17.5f, 20f );
			if ( Craft.Kind == AircraftKind.Fighter2 ) _enginePoint = new Vector3( -249f, 19f, 20f );
		}
		_span = WingArm > 0f ? MathX.Clamp( WingArm, 2f, 1800f ) : bomber ? 388f : heli ? 86f : Craft.Kind == AircraftKind.Fighter3 ? 157f : 116f;
		_aft = TailArm > 0f ? MathX.Clamp( TailArm, 2f, 2200f ) : _tailCut < -5f ? -_tailCut * 1.17f : _halfLength * .78f;
		if ( _authored )
		{
			_tailCut = _roots[1].IsValid() ? -_aft * .77f : 0f;
			_wingCut = _roots[2].IsValid() || _roots[3].IsValid() ? _span * .55f : 0f;
		}
		_rightLimit = _wingCut > 0f ? _wingCut : _span * .55f;
		float spacing = EngineSpacing > 0f ? MathX.Clamp( EngineSpacing, 1f, 1800f ) : MathX.Clamp( AbsPart( _enginePoint.y ), 12f, 1800f );
		for ( int i = 0; i < _motors; i++ )
		{
			float side = _motors == 1 ? 0f : 1f - 2f * i / (_motors - 1);
			_ports[i] = new Vector3( _enginePoint.x, spacing * side, _enginePoint.z );
			if ( bomber && _motors == 4 && EngineSpacing <= 0f )
				_ports[i] = i == 0 || i == 3 ? new Vector3( 319, i == 0 ? 481 : -481, 76 ) : new Vector3( 466, i == 1 ? 247 : -247, 68 );
			if ( bomber && !_authored ) _motorSection[i] = side > .01f ? 2 : side < -.01f ? 3 : 0;
			if ( sockets == null || !sockets[i].IsValid() ) continue;
			_ports[i] = WorldRotation.Inverse * (sockets[i].WorldPosition - WorldPosition);
			for ( var p = sockets[i].Parent; p.IsValid() && p != GameObject; p = p.Parent )
				for ( int j = 1; j <= 3; j++ )
					if ( p == _roots[j] ) _motorSection[i] = j;
		}
		foreach ( var box in GetComponents<BoxCollider>() )
		{
			if ( box.IsTrigger || box.Center.z >= 0f || box.Scale.z > 10.1f ) continue;
			_supports.Add( box );
		}
		CurrentMass = Craft.Configuration.Mass;
		CurrentInertia = Craft.Configuration.Inertia;
	}
	internal int GearIndex( Vector3 p )
	{
		if ( _conventional ) return AbsPart( p.y ) < 12f ? 0 : p.y > 0 ? 1 : 2;
		return AbsPart( p.y ) < 12f || p.x > _halfLength * .31f ? 0 : p.y > 0 ? 1 : 2;
	}
	public Vector3 EnginePoint( int k ) => k >= 0 && k < _motors ? _ports[k] : Vector3.Zero;
	public float MotorHealth( int k ) => k == 0 ? Motors.x : k == 1 ? Motors.y : k == 2 ? Motors.z : MotorFour;
	private float Shaft( int k )
	{
		if ( k < 0 || k >= _motors ) return 0f;
		float hp = MotorHealth( k );
		if ( hp <= .02f ) return 0f;
		return hp * (1.35f - .35f * hp);
	}
	internal float PropDrive( int hub ) => Shaft( (hub - 2) / 2 ) * RotorStrength( hub );
	public float Output( int k )
	{
		float shaft = Shaft( k );
		if ( shaft <= 0f || Craft.Kind != AircraftKind.Bomber ) return shaft;
		int first = 2 + k * 2;
		return shaft * .5f * (RotorStrength( first ) + RotorStrength( first + 1 ));
	}
	public float AvailablePower
	{
		get
		{
			if ( _motors == 0 ) return 1f;
			int lost = Craft.LostRotors;
			if ( _priorLost == lost && _priorMotors == Motors && _priorFourth == MotorFour &&
				_priorPort == PortWear && _priorStarboard == StarboardWear ) return _power;
			_priorPort = PortWear; _priorStarboard = StarboardWear;
			_priorLost = lost; _priorMotors = Motors; _priorFourth = MotorFour;
			float total = 0f;
			for ( int i = 0; i < _motors; i++ ) total += Output( i );
			_power = total / _motors;
			return _power;
		}
	}
	public int HottestMotor()
	{
		int hot = -1;
		for ( int i = 0; i < _motors; i++ )
		{
			if ( _motorSection[i] != 0 && Detached( _motorSection[i] ) ) continue;
			if ( MotorHealth( i ) < .57f && (hot < 0 || MotorHealth( i ) < MotorHealth( hot )) ) hot = i;
		}
		return hot;
	}
	private int MotorAt( Vector3 point )
	{
		int best = -1;
		float min = 1f;
		bool prop = Craft.Kind == AircraftKind.Bomber;
		bool rotor = Craft.Configuration.Rotorcraft;
		for ( int i = 0; i < _motors; i++ )
		{
			if ( _motorSection[i] != 0 && Detached( _motorSection[i] ) ) continue;
			var v = point - _ports[i];
			var local = new Vector3( (v.x - (prop ? 0f : rotor ? 3f : 52f)) / (prop ? 144f : rotor ? 81f : 105f),
				v.y / (prop ? 45f : rotor ? 38f : 26f), v.z / (prop ? 52f : rotor ? 31f : 29f) );
			float distance = local.LengthSquared;
			// A socket lies on the exhaust face. Break ties at very close stations
			// by proximity to the nozzle itself, including asymmetric custom rigs.
			float socket = v.LengthSquared / 400f;
			if ( socket < distance ) distance = socket;
			if ( distance < min ) { min = distance; best = i; }
		}
		return best;
	}
	private int LegAt( Vector3 point )
	{
		if ( !_rig.IsValid() || !_rig.HasGear ) return -1;
		foreach ( var box in _supports )
		{
			if ( !box.IsValid() || !box.Enabled ) continue;
			var d = point - box.Center;
			if ( AbsPart( d.x ) < box.Scale.x * .58f + 6f && AbsPart( d.y ) < box.Scale.y * .6f + 5f && d.z > -13f && d.z < 24f )
				return GearIndex( box.Center );
		}
		return -1;
	}
	private void SetMotor( int k, float amount )
	{
		if ( k == 3 ) MotorFour = amount;
		else Motors = Edited( Motors, k, amount );
	}
	private float PartHealth( int section ) => section == 1 ? Sections.z : section == 2 ? Sections.x : Sections.y;
	private void SetSection( int section, float hp ) => Sections = Edited( Sections, section == 1 ? 2 : section-2, hp );
	private void Lose( int section, int hub, Vector3 pt )
	{
		if ( section <= 3 && Detached( section ) ) return;
		if ( section == 4 && (hub < 0 || hub >= 10 || (Craft.LostRotors & (1 << hub)) != 0) ) return;
		BalanceMass();
		if ( section == 4 )
		{
			Craft.LostRotors |= 1 << hub;
			SetDrive( hub, 0f );
		}
		else
		{
			SetSection( section, 0f );
			Missing |= 1 << section;
			if ( section == 1 && _conventional )
			{
				Craft.LostRotors |= 2;
				Drives = Edited( Drives, 1, 0f );
				if ( _folder != "st_helicopters/huey/fracture/" ) Legs = Edited( Legs, 0, 0f );
			}
			for ( int i = 0; i < _motors; i++ )
				if ( _motorSection[i] == section )
				{
					SetMotor( i, 0f );
					if ( Craft.Kind == AircraftKind.Bomber ) Craft.LostRotors |= 3 << (2 + 2*i);
				}
			if ( section >= 2 && Craft.Kind == AircraftKind.Bomber )
			{
				Legs = Edited( Legs, section - 1, 0f );
			}
		}
		Tear = section == 1 ? new Vector3( -_aft * .8f, 0, 35 ) :
			section == 2 || section == 3 ? new Vector3( pt.x, section == 2 ? _rightLimit : -_rightLimit, pt.z ) : pt;
		bool critical = section == 1 || (section == 2 || section == 3) && !Craft.Configuration.Rotorcraft ||
			section == 4 && hub < 2 && (hub == 0 || !_conventional);
		if ( critical && Loss == 0 ) Loss = section;
		if ( critical ) { Craft.Hover = false; Craft.State = AircraftLifecycle.Emergency; }
		if ( Craft.Body.IsValid() ) { Craft.Body.Sleeping = false; Craft.Velocity = Craft.Body.Velocity; }
		ShowLoss();
		BalanceMass();
	}

	// Bind physical state to the body once, then only touch it after a change of topology.
	internal void BalanceMass()
	{
		if ( !Craft.IsValid() || !Craft.Body.IsValid() || !Networking.IsHost || IsProxy ) return;
		Layout();
		int rotors = Craft.LostRotors;
		if ( _massReady && _massMask == Missing && _lastRotors == rotors ) return;
		var body = Craft.Body;
		if ( !_massReady ) { _initialCenter = body.MassCenter; _massReady = true; }
		_massMask = Missing; _lastRotors = rotors;
		if ( Missing == 0 && rotors == 0 ) return;
		float weight = 1f;
		Vector3 moment = Vector3.Zero;
		Vector3 inertia = Craft.Configuration.Inertia;
		float mass = Craft.Configuration.Mass;
		for ( int part = 1; part <= 13; part++ )
		{
			if ( part < 4 ? !Detached( part ) : (rotors & (1 << (part - 4))) == 0 ) continue;
			bool tail = part == 1;
			bool rotor = part >= 4;
			float fraction = rotor ? (part > 5 ? .003f : part == 5 && _conventional ? .006f : .027f) :
				tail ? (TailMassFraction > 0 ? MathX.Clamp( TailMassFraction, .01f, .18f ) : .082f) :
				WingMassFraction > 0 ? MathX.Clamp( WingMassFraction, .01f, .22f ) :
				Craft.Configuration.Rotorcraft ? .027f : Craft.Kind == AircraftKind.Bomber ? .142f : .105f;
			var arm = tail ? new Vector3( -_aft, 0, 19 ) : rotor ?
				(part >= 6 ? _ports[(part-6)/2] : part == 5 && _conventional ? new Vector3( -_aft, 0, 42 ) : Vector3.Up * 88f) :
				new Vector3( 0, part == 2 ? _span : -_span, 8 );
			weight -= fraction;
			moment -= arm * fraction;
			var sq = arm * arm;
			inertia -= (new Vector3( sq.y + sq.z, sq.x + sq.z, sq.x + sq.y ) * (mass * fraction));
		}
		CurrentMass = mass * weight;
		Balance = moment / weight;
		var baseI = Craft.Configuration.Inertia;
		var offset = Balance * Balance;
		inertia -= new Vector3( offset.y + offset.z, offset.x + offset.z, offset.x + offset.y ) * CurrentMass;
		CurrentInertia = new Vector3( MathX.Clamp( inertia.x, baseI.x * .36f, baseI.x ), MathX.Clamp( inertia.y, baseI.y * .36f, baseI.y ), MathX.Clamp( inertia.z, baseI.z * .36f, baseI.z ) );
		body.MassOverride = CurrentMass;
		body.MassCenterOverride = _initialCenter + Balance;
		body.OverrideMassCenter = true;
		body.InertiaTensor = CurrentInertia;
	}

	public void ShellStrike( GameObject shooter, Vector3 hit, int hub )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed || !Craft.IsValid() ) return;
		Layout();
		var pt = WorldRotation.Inverse * (hit - WorldPosition);
		if ( hub < 0 && _rig.IsValid() ) hub = _rig.HubAt( hit );
		bool tail = (!_authored || _roots[1].IsValid()) && pt.x < (_tailCut < 0f ? _tailCut : _center - _halfLength * .76f);
		bool wing = _wingCut > 0f && AbsPart( pt.y ) > _rightLimit;
		int section = hub >= 0 && hub < 10 ? 4 : tail ? 1 : wing ? (pt.y > 0f ? 2 : 3) : 0;
		float before = Health;
		if ( section > 0 && section < 4 && Detached( section ) || section == 4 && (Craft.LostRotors & (1 << hub)) != 0 ) return;
		ImpactSequence++;
		if ( section == 0 || !Craft.Body.IsValid() )
		{
			HullHealth = 0f;
			UpdateFailure();
			Feedback( shooter, "FUSELAGE", before, 0f, true );
			return;
		}
		Lose( section, hub, pt );
		HullHealth = Unit( HullHealth - (section == 4 ? .17f : .32f) );
		UpdateFailure();
		Feedback( shooter, section == 1 ? "TAIL LOST" : section == 2 ? "LEFT WING LOST" : section == 3 ? "RIGHT WING LOST" :
			hub >= 2 ? "PROP LOST" : hub == 1 && _conventional ? "TAIL ROTOR LOST" : "ROTOR LOST", before - Health, 0f, Destroyed );
	}

	private string PartName( int i ) => i == 1 ? "tail" : i == 2 ? "left" : i == 3 ? "right" : "center";
	private bool GoesWithPart( ModelRenderer mesh, int part )
	{
		string name = mesh.GameObject.Name;
		if ( part == 1 ) return name == "rudder" || name == "wheel_rear" || name.StartsWith( "strut_rear" ) || name.StartsWith( "gear_rear" ) ||
			(name.StartsWith( "stab_" ) && Craft.Kind != AircraftKind.Fighter2);
		if ( part != 2 && part != 3 ) return false;
		if ( name.StartsWith( "ail_" ) || name.StartsWith( "flap_" ) || name.StartsWith( "slat_" ) )
			return name.EndsWith( part == 2 ? "_l" : "_r" );
		if ( Craft.Kind != AircraftKind.Bomber ) return false;
		if ( name.StartsWith( "well_main_" ) ) return name.EndsWith( part == 2 ? "0" : "1" );
		return (name.StartsWith( "truck_" ) || name.StartsWith( "wheel_" ) || name.StartsWith( "gear_" )) &&
			name.Contains( part == 2 ? "_left" : "_right" );
	}

	protected override void OnUpdate()
	{
		if ( Missing != _shown && !_broken ) ShowLoss();
	}

	internal void RotorContact( int k, Vector3 hit )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed ) return;
		Layout();
		Lose( 4, k, WorldRotation.Inverse * (hit - WorldPosition) );
	}
	private void SetDrive( int k, float hp )
	{
		if ( k < 2 ) { Drives = Edited( Drives, k, Unit( hp ) ); return; }
		int shift = ((k - 2) & 3) * 8;
		int old = k < 6 ? PortWear : StarboardWear;
		int wear = Wear( k + 5, hp, 255 );
		int value = (old & ~(255 << shift)) | (wear << shift);
		if ( k < 6 ) PortWear = value;
		else StarboardWear = value;
	}
	public float RotorStrength( int k )
	{
		if ( k < 0 || k >= 10 || (Craft.LostRotors & (1 << k)) != 0 ) return 0f;
		if ( k < 2 ) return k == 0 ? Drives.x : Drives.y;
		int wear = k < 6 ? PortWear : StarboardWear;
		return 1f - ((wear >> (((k - 2) & 3) * 8)) & 255) / 255f;
	}
	private bool PartImpact( DamageInfo hit, Vector3 point, float severity, int tracedHub, int tracedControl )
	{
		if ( !Craft.IsValid() ) return false;
		Layout();
		int hub = tracedHub >= 0 ? tracedHub : _rig.IsValid() ? _rig.HubAt( hit.Position ) : -1;
		int gear = LegAt( point );
		int motor = MotorAt( point );
		int surface = tracedControl >= 0 ? tracedControl : !hit.IsExplosion && hub < 0 && gear < 0 && _rig.IsValid() && !Craft.Configuration.Rotorcraft ?
			_rig.ControlAt( hit.Position ) : -1;
		int part = _tailCut < 0 && point.x < _tailCut ? 1 :
			_wingCut > 0 && AbsPart( point.y ) > _rightLimit ? (point.y > 0f ? 2 : 3) : 0;
		float strength = JointStrength > 0f ? MathX.Clamp( JointStrength, .25f, 4f ) : 1f;
		float hp;
		float before = Health;
		float transfer;
		string label;
		if ( hub >= 0 )
		{
			SetDrive( hub, RotorStrength( hub ) - severity * 3.2f / strength );
			hp = RotorStrength( hub );
			if ( hp <= 0f ) Lose( 4, hub, point );
			label = hub >= 2 ? $"PROP {hub-1}" : hub == 0 ? "MAIN ROTOR" : _conventional ? "TAIL ROTOR" : "LOWER ROTOR";
			transfer = .34f;
		}
		else if ( gear >= 0 )
		{
			hp = Unit( GearStrength( gear ) - severity * 4f / strength );
			Legs = Edited( Legs, gear, hp );
			label = gear == 0 ? (_conventional ? "AFT GEAR" : "NOSE GEAR") : gear == 1 ? "LEFT GEAR" : "RIGHT GEAR";
			transfer = .2f;
		}
		else if ( surface >= 0 && ControlTravel( surface ) > 0f )
		{
			SetTravel( surface, ControlTravel( surface ) - severity * 5.2f / strength );
			hp = ControlTravel( surface );
			label = ControlName( surface );
			transfer = .23f;
		}
		else if ( motor >= 0 )
		{
			hp = Unit( MotorHealth( motor ) - severity * 2.85f );
			SetMotor( motor, hp );
			label = $"ENGINE {motor+1}";
			transfer = .61f;
			if ( hp < .3f ) FuelHealth = Unit( FuelHealth - severity * .46f );
		}
		else if ( part != 0 )
		{
			// A repeated direct hit on a discarded mesh must not hit the core.
			// Area damage remains valid even when its origin is outside the hull.
			if ( Detached( part ) ) return !hit.IsExplosion;
			hp = Unit( PartHealth( part ) - severity * (part == 1 ? 2.65f : 2.18f) / strength );
			SetSection( part, hp );
			if ( hp <= 0f ) Lose( part, -1, point );
			label = part == 1 ? "TAIL" : part == 2 ? "LEFT WING" : "RIGHT WING";
			transfer = .41f;
		}
		else return false;
		HullHealth = Unit( HullHealth - severity * transfer );
		if ( hit.IsExplosion ) ApplySubsystemDamage( 3, severity * .13f );
		ImpactSequence++;
		UpdateFailure();
		Feedback( hit.Attacker, label, before - Health, hp, Destroyed );
		return true;
	}

	private void RestoreParts( float amount )
	{
		Layout();
		for ( int i = 0; i < _motors; i++ )
			if ( _motorSection[i] == 0 || !Detached( _motorSection[i] ) )
				SetMotor( i, Unit( MotorHealth( i ) + amount ) );
		for ( int i = 1; i <= 3; i++ )
		{
			if ( !Detached( i ) ) SetSection( i, Unit( PartHealth( i ) + amount ) );
			if ( i == 1 || Craft.Kind != AircraftKind.Bomber || !Detached( i ) )
				Legs = Edited( Legs, i-1, Unit( GearStrength( i-1 ) + amount ) );
		}
		int count = Craft.Kind == AircraftKind.Bomber ? 10 : 2;
		for ( int i = 0; i < count; i++ )
			if ( (Craft.LostRotors & (1 << i)) == 0 && (i < 2 || _carry != null || PropWear) )
				SetDrive( i, RotorStrength( i ) + amount );
		if ( ControlWear != 0 || _carry != null )
			for ( int i = 0; i < 7; i++ )
				SetTravel( i, ControlTravel( i ) + amount );
	}

	private void ShowLoss()
	{
		if ( !Craft.IsValid() || _shown == Missing || _broken ) return;
		Layout();
		bool near = Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - WorldPosition).LengthSquared < 18000f * 18000f;
		if ( !_split && !_authored && _skin.IsValid() && _folder != null )
		{
			int total = _wingCut > 0f ? 4 : 2;
			var parts = new Model[total];
			for ( int i = 0; i < total; i++ )
			{
				parts[i] = Model.Load( _folder + PartName( i ) + ".vmdl" );
				if ( !parts[i].IsValid() || parts[i].IsError ) { _shown = Missing; return; }
			}
			_split = true;
			_skin.Model = parts[0];
			for ( int i = 1; i < total; i++ )
			{
				var section = new GameObject( _skin.GameObject, true, "Attached section" );
				section.NetworkMode = NetworkMode.Never;
				section.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				section.LocalPosition = Vector3.Zero;
				section.LocalRotation = Rotation.Identity;
				var copy = section.AddComponent<ModelRenderer>();
				copy.Model = parts[i]; copy.Tint = _skin.Tint;
				_panels[i] = copy;
			}
		}
		var hull = GetComponent<ModelCollider>();
		for ( int part = 1; part <= 3; part++ )
		{
			if ( !Detached( part ) || (_shown & (1 << part)) != 0 ) continue;
			var panel = _panels[part];
			if ( panel.IsValid() )
			{
				if ( near ) Detach( panel, panel.Model, Craft.Velocity, part == 1 ? 0 : part, true, true );
				panel.Enabled = false;
			}
			if ( _roots[part].IsValid() )
			{
				int count = 0;
				if ( near )
					foreach ( var mesh in _roots[part].GetComponentsInChildren<ModelRenderer>( true ) )
						if ( mesh.Active && mesh.Model.IsValid() && count++ < 6 ) Detach( mesh, mesh.Model, Craft.Velocity, part, count == 1, count == 1 );
				_roots[part].Enabled = false;
			}
			foreach ( var mesh in GetComponentsInChildren<ModelRenderer>( true ) )
			{
				if ( !mesh.IsValid() || !mesh.Enabled || !GoesWithPart( mesh, part ) || !mesh.Model.IsValid() ) continue;
				if ( near && mesh.Active && !mesh.GameObject.Name.StartsWith( "well_" ) && !mesh.GameObject.Name.StartsWith( "truck_" ) ) Detach( mesh, mesh.Model, Craft.Velocity, 2, false, false );
				mesh.Enabled = false;
			}
			foreach ( var box in GetComponents<BoxCollider>() )
			{
				if ( box.IsTrigger ) continue;
				if ( part == 1 )
				{
					if ( box.Center.x < _tailCut ) box.Enabled = false;
					else if ( !hull.IsValid() )
					{
						float cut = _tailCut - box.Center.x + box.Scale.x * .5f;
						if ( cut > 0f )
						{
							box.Center += Vector3.Forward * (cut * .5f);
							box.Scale -= Vector3.Forward * cut;
						}
					}
					continue;
				}
				float sign = part == 2 ? 1f : -1f;
				if ( box.Scale.z <= 10.1f && box.Center.z < 0f && Craft.Kind != AircraftKind.Bomber ) continue;
				if ( sign * box.Center.y >= _rightLimit ) box.Enabled = false;
				else if ( !hull.IsValid() )
				{
					float trim = box.Scale.y * .5f + sign * box.Center.y - _rightLimit;
					if ( trim <= 0f ) continue;
					box.Center -= Vector3.Left * (sign * trim * .5f);
					box.Scale -= Vector3.Left * trim;
				}
			}
		}
		if ( _split && hull.IsValid() && _folder.StartsWith( "aircraft/" ) )
		{
			string key = Missing == 2 ? "tail" : Missing == 4 ? "left" : Missing == 8 ? "right" : Missing.ToString();
			var reduced = Model.Load( _folder + "loss_" + key + ".vmdl" );
			if ( reduced.IsValid() && !reduced.IsError ) hull.Model = reduced;
		}
		_shown = Missing;
	}

	internal void Fall( float dt )
	{
		var body = Craft.Body;
		_fallAge += dt;
		var v = body.Velocity;
		Craft.Velocity = v;
		Craft.Grounded = false;
		Craft.State = AircraftLifecycle.Emergency;
		if ( AvailablePower <= .02f || Craft.Fuel <= 0f ) Craft.EngineOn = false;
		if ( !Craft.EngineOn ) Craft.Spool = Unit( Craft.Spool - dt * .34f );
		Craft.Throttle = Unit( Craft.Throttle - dt * .18f );
		AircraftFlightPhysics.Step( Craft, dt );
		// Native impact reports catch high-speed contacts. Check slow/parked wrecks too.
		if ( _fallAge > .07f && v.LengthSquared < 250f * 250f && Craft.HasGroundSupport( 2f ) )
			HullHealth = 0f;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + v * dt ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
		if ( hit.Hit && !hit.StartedSolid ) HullHealth = 0f;
		if ( HullHealth <= 0f ) UpdateFailure();
	}


	private bool _wreckPresented;
	private float _halfLength = 250f, _sideLimit = 1600f, _center;
	protected override void OnStart()
	{
		// Choose the largest central volume. A tail boom can be longer than the cabin.
		float largest = 0f;
		foreach ( var box in GetComponents<BoxCollider>() )
		{
			var size = box.Scale;
			float volume = size.x * size.y * size.z;
			if ( box.Center.y * box.Center.y > 100f || size.x < 100f || size.z < 12f || volume <= largest ) continue;
			largest = volume;
			_halfLength = size.x * .5f;
			_sideLimit = size.y * size.y * .25f;
			_center = box.Center.x;
		}
		IdentifyHull();
		Layout();
		if ( !DamageReceiver.IsValid() ) DamageReceiver = GetComponent<Prop>();
		if ( !DamageReceiver.IsValid() ) return;
		if ( Networking.IsHost && !IsProxy )
		{
			DamageReceiver.Health = 1000000000f;
		}
		DamageReceiver.OnPropTakeDamage = ApplyDamage;
	}
	protected override void OnDestroy()
	{
		if ( DamageReceiver.IsValid() ) DamageReceiver.OnPropTakeDamage = null;
	}

	public static AircraftSubsystemState StateFor( float health ) => health <= .03f ? AircraftSubsystemState.Failed :
		health < .22f ? AircraftSubsystemState.Critical : health < .5f ? AircraftSubsystemState.SevereDamage :
		health < .85f ? AircraftSubsystemState.MinorDamage : AircraftSubsystemState.Healthy;

	private static float Efficiency( float health ) => health <= .03f ? 0f : MathX.Clamp( health * 1.12f - .08f, .04f, 1f );

	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent e )
	{
		// Native impact damage stays calibrated for airframe crashes, but bumping into a parked
		// or slow airframe must not hurt players outside it. Occupants keep their crash injuries.
		if ( e.Cancelled || e.Victim is null || e.DamageInfo is null || e.DamageInfo.Attacker is null ) return;
		if ( !e.DamageInfo.Tags.Contains( "impact" ) ) return;
		var attacker = e.DamageInfo.Attacker.GetComponentInParent<AircraftController>( true );
		if ( attacker is null || attacker != Craft ) return;
		var victim = e.Victim.GetComponent<Player>();
		if ( victim is null || !victim.IsValid() ) return;
		if ( victim.GetComponentInParent<AircraftController>( true ) == Craft ) return;
		e.Cancelled = true;
	}

	public void ApplyDamage( DamageInfo damage ) => ApplyContact( damage, -1, -1 );
	internal void ApplyContact( DamageInfo damage, int tracedHub, int tracedControl )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed || !float.IsFinite( damage.Damage ) || damage.Damage <= 0f ) return;
		if ( DamageReceiver.IsValid() ) DamageReceiver.Health = 1000000000f;
		// Rigidbody's native collision adapter is calibrated with MinImpactDamageSpeed == ImpactDamage == 125.
		// Its own impact damage equals contact normal speed; the native other-target branch adds a 1.2 factor.
		// Keep the common debounce in ApplyImpact so multiple shapes or reciprocal events cannot stack one crash.
		if ( damage.Tags.Has( "impact" ) )
		{
			if ( damage.Attacker.IsValid() && damage.Attacker.GetComponentInParent<Player>( true ).IsValid() ) return;
			if ( !Falling && Craft.IsValid() && Craft.Body.IsValid() && Craft.Body.Velocity.Length < 100f && damage.Damage < 600f ) return;
			ApplyImpact( damage.Damage, damage.Position );
			return;
		}
		if ( damage.Tags.Has( "st_air_direct" ) )
		{
			var lost = Health;
			HullHealth = 0f;
			UpdateFailure();
			Feedback( damage.Attacker, "AIRFRAME", lost, 0f, true );
			return;
		}
		float bonus = damage.Tags.Has( "st_air_splash" ) ? 3f : damage.Tags.Has( "st_shell_splash" ) ? 1.8f :
			damage.Tags.Has( "st_drone_splash" ) ? 1.55f : damage.Tags.Has( "st_support_gun" ) ? 1.65f : 1f;
		var severity = bonus * damage.Damage / MaxHealth * (damage.IsExplosion ? .82f : .52f);
		if ( Craft?.Difficulty == AircraftDifficulty.Arcade ) severity *= .7f;
		if ( Craft?.Difficulty == AircraftDifficulty.Hardcore ) severity *= 1.35f;
		var pt = WorldRotation.Inverse * (damage.Position - WorldPosition);
		bool rotor = Craft.IsValid() && Craft.Configuration.Rotorcraft;
		float x = (pt.x - _center) / _halfLength;
		if ( PartImpact( damage, pt, severity, tracedHub, tracedControl ) ) return;
		bool side = pt.y * pt.y > _sideLimit;
		int module;
		float scale;
		string zone;
		if ( rotor && pt.z > 54f && x > -.64f ) { module = 2; scale = 1.18f; zone = "ROTOR"; }
		else if ( x < (rotor ? -1f : -.74f) ) { module = 1; scale = .84f; zone = "TAIL"; }
		else if ( rotor && side ) { module = 4; scale = .8f; zone = pt.y > 0f ? "LEFT MOUNT" : "RIGHT MOUNT"; }
		else if ( side ) { module = 2; scale = .72f; zone = pt.y > 0f ? "LEFT WING" : "RIGHT WING"; }
		else if ( x < -.26f || rotor && pt.z > 21f && x < .33f ) { module = 0; scale = 1.28f; zone = "ENGINE"; }
		else if ( x > .54f ) { module = 4; scale = .95f; zone = "NOSE"; }
		else { module = 3; scale = 1f; zone = "FUSELAGE"; }
		float before = Health;
		HullHealth = MathX.Clamp( HullHealth - severity * .65f * scale, 0f, 1f );
		ImpactSequence++;
		ApplySubsystemDamage( module, severity * (damage.IsExplosion ? .88f : 1.1f) );
		if ( damage.IsExplosion )
			for ( int i = 0; i < 5; i++ ) if ( i != module ) ApplySubsystemDamage( i, severity * .13f );
		var remaining = module == 0 ? EngineHealth : module == 1 ? ControlsHealth : module == 2 ? LiftHealth : module == 3 ? FuelHealth : AbilityHealth;
		Feedback( damage.Attacker, zone, before - Health, remaining, Destroyed );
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

	public void ApplySubsystemDamage( int subsystem, float amount )
	{
		if ( !Networking.IsHost || IsProxy || !float.IsFinite( amount ) || amount <= 0f ) return;
		switch ( subsystem )
		{
			case 0: EngineHealth = MathX.Clamp( EngineHealth - amount, 0f, 1f ); break;
			case 1: ControlsHealth = MathX.Clamp( ControlsHealth - amount, 0f, 1f ); break;
			case 2: LiftHealth = MathX.Clamp( LiftHealth - amount, 0f, 1f ); break;
			case 3: FuelHealth = MathX.Clamp( FuelHealth - amount, 0f, 1f ); break;
			case 4: AbilityHealth = MathX.Clamp( AbilityHealth - amount, 0f, 1f ); break;
		}
		UpdateFailure();
	}

	private float _peakImpact;
	private int _fracture;
	private Vector3 _contactPoint;

	// Defer mesh/collider changes until the native contact callback has unwound.
	private void ContactLoading( float delta, Vector3 point )
	{
		Layout();
		int gear = WorldRotation.Up.z > .55f ? LegAt( point ) : -1;
		float strength = JointStrength > 0f ? MathX.Clamp( JointStrength, .25f, 4f ) : 1f;
		float load = delta / strength;
		if ( gear >= 0 )
		{
			Legs = Edited( Legs, gear, Unit( GearStrength( gear ) - load * 1.24f ) );
			return;
		}
		int part = _tailCut < 0f && point.x < _tailCut ? 1 :
			_wingCut > 0f && AbsPart( point.y ) > _rightLimit ? (point.y > 0f ? 2 : 3) : 0;
		if ( part == 0 || Detached( part ) ) return;
		float lever = part == 1 ? AbsPart( point.x ) / _aft : AbsPart( point.y ) / _span;
		float remaining = Unit( PartHealth( part ) - load * MathX.Clamp( .64f + lever * .59f, .9f, 1.84f ) );
		SetSection( part, remaining );
		if ( remaining <= 0f ) { _fracture = part; _contactPoint = point; }
	}

	public void ApplyImpact( float speed, Vector3 position )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed || !float.IsFinite( speed ) || speed <= 0f ) return;
		if ( Falling )
		{
			// Several shapes report the same brush with an obstacle. A second report
			// in that contact must not immediately detonate the newly torn airframe.
			if ( (float)_impactCooldown > 0f && speed < 780f ) return;
			HullHealth = 0f; UpdateFailure(); return;
		}
		if ( speed <= 270f ) return;
		// Native impact reports closing speed along the contact normal, not airspeed.
		var threshold = 780f;
		if ( Craft?.Difficulty == AircraftDifficulty.Arcade ) threshold *= 1.10f;
		if ( Craft?.Difficulty == AircraftDifficulty.Hardcore ) threshold *= .85f;
		var severity = MathX.Clamp( (speed - 270f) / (threshold - 270f), 0f, 1f );
		// Native damage and several colliders can report the same crash in either order.
		// Charge only the difference to the strongest contact, including fatal upgrades.
		var previous = (float)_impactCooldown > 0f ? _peakImpact : 0f;
		if ( severity <= previous ) return;
		_peakImpact = severity;
		if ( previous == 0f )
		{
			_impactCooldown = .18f;
			ImpactSequence++;
			AircraftEffects.Present( Scene, position, SatelliteFx.TracerImpact, .8f, MathX.Clamp( speed * .025f, 8f, 35f ) );
		}
		var delta = severity - previous;
		if ( severity < 1f && Craft.IsValid() )
			ContactLoading( delta, WorldRotation.Inverse * (position - WorldPosition) );
		HullHealth = severity >= 1f ? 0f : MathX.Clamp( HullHealth - delta * (severity + previous), 0f, 1f );
		ControlsHealth = MathX.Clamp( ControlsHealth - delta * .42f, 0f, 1f );
		LiftHealth = MathX.Clamp( LiftHealth - delta * .55f, 0f, 1f );
		EngineHealth = MathX.Clamp( EngineHealth - delta * .3f, 0f, 1f );
		if ( severity > .6f ) FuelHealth = MathX.Clamp( FuelHealth - (severity - (previous > .6f ? previous : .6f)) * .75f, 0f, 1f );
		UpdateFailure();
	}

	public void Tick( float dt )
	{
		if ( !Networking.IsHost || IsProxy || !Craft.IsValid() ) return;
		if ( !Destroyed && _fracture != 0 )
		{
			Lose( _fracture, -1, _contactPoint );
			_fracture = 0;
		}
		if ( !Destroyed && (!_massReady || _massMask != Missing || _lastRotors != Craft.LostRotors) ) BalanceMass();
		if ( Burning && !Destroyed )
		{
			HullHealth = MathX.Clamp( HullHealth - dt * .012f, 0f, 1f );
			EngineHealth = MathX.Clamp( EngineHealth - dt * .009f, 0f, 1f );
			FuelHealth = MathX.Clamp( FuelHealth - dt * .008f, 0f, 1f );
		}
		UpdateFailure();
		if ( !Destroyed || _wreckPresented ) return;
		_wreckPresented = true;
		Craft.EngineOn = false;
		BreakApart( Craft.Velocity, Craft.LostRotors );
		if ( Craft.Configuration.Rotorcraft ) Craft.LostRotors |= 3;
		if ( Craft.Kind == AircraftKind.Bomber ) Craft.LostRotors |= 1020;
		AircraftEffects.Present( Scene, WorldPosition, SatelliteFx.BombImpact, 8f, Craft.Kind == AircraftKind.Bomber ? 265f : Craft.Configuration.Rotorcraft ? 145f : 176f, audioOverride: "airframe_wreck", ignoreHull: GameObject );
		{
			// Snapshot before the first death detaches a rider from the chair hierarchy.
			var crew = new System.Collections.Generic.List<Player>();
			var pilot = Craft.PilotController;
			if ( pilot.IsValid() && pilot.GetComponent<Player>( true ).IsValid() ) crew.Add( pilot.GetComponent<Player>( true ) );
			foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>( true ) )
			{
				if ( seat.Aircraft != Craft ) continue;
				var rider = seat.Rider();
				if ( !rider.IsValid() ) continue;
				var passenger = rider.GetComponent<Player>( true );
				if ( passenger.IsValid() && !crew.Contains( passenger ) ) crew.Add( passenger );
			}
			foreach ( var actor in crew )
			{
				if ( !actor.IsValid() || actor.Health <= 0f ) continue;
				var blast = new DamageInfo( 10000f, GameObject, GameObject ) { Origin = WorldPosition, Position = actor.WorldPosition };
				blast.Tags.Add( "explosion" );
				actor.OnDamage( blast );
			}
		}
	}

	private bool _broken;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BreakApart( Vector3 velocity, int lost )
	{
		if ( _broken ) return;
		_broken = true;
		var nearby = Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - WorldPosition).LengthSquared < 18000f * 18000f;
		var bridge = GetComponent<AircraftAnimationBridge>();
		if ( nearby && bridge.IsValid() ) bridge.ScatterRotors( lost );
		int count = 0;
		var quality = SatelliteVfxSettings.GetQuality();
		var trailLimit = quality < 2 || !nearby || (Scene.Camera.WorldPosition - WorldPosition).Length > 8000f ? 0 : quality == 2 ? 2 : 3;
		var hullSplit = false;
		foreach ( var mesh in GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( !mesh.IsValid() || mesh.GameObject.GetComponentInParent<Player>( true ).IsValid() ) continue;
			bool visible = mesh.Active;
			mesh.Enabled = false;
			if ( !nearby || !visible || !mesh.Model.IsValid() || mesh.Model.IsError ) continue;
			var name = mesh.GameObject.Name;
			if ( (name == "Attached section" || name == "body") && _folder != null && mesh.Model.Name.Contains( "/fracture/" ) )
			{
				Detach( mesh, mesh.Model, velocity, count, true, count < trailLimit );
				count++;
				continue;
			}
			if ( name == "body" && !hullSplit && Craft.IsValid() )
			{
				hullSplit = true;
				SplitHull( mesh, velocity, quality, trailLimit );
				continue;
			}
			if ( count >= (quality < 2 ? 6 : 14) ) continue;
			if ( !(name.StartsWith( "wheel_" ) || name.StartsWith( "ail_" ) || name.StartsWith( "flap_" ) ||
				name.StartsWith( "stab_" ) || name.StartsWith( "slat_" ) || name.StartsWith( "prop_" ) ||
				name.EndsWith( "_slide" ) || name == "rudder" || name == "door_r" || name == "glass") ) continue;
			Detach( mesh, mesh.Model, velocity, count, false, false );
			count++;
		}
	}

	private void SplitHull( ModelRenderer mesh, Vector3 velocity, int quality, int trailLimit )
	{
		// Only the matching donor has the same local origin and surface layout.
		var key = Craft.Kind switch {
			AircraftKind.Ka50 => "ka", AircraftKind.Ka27M => "ka27m",
			AircraftKind.Fighter1 => "fh", AircraftKind.Fighter2 => "ra",
			AircraftKind.Fighter3 => "su", AircraftKind.Bomber => "tu", _ => ""
		};
		var donor = key == "ka27m" ? "aircraft/q04_review/ka27m/body24.vmdl" : $"aircraft/pack18/{key}/body.vmdl";
		if ( key == "" || !string.Equals( mesh.Model.Name, donor, System.StringComparison.OrdinalIgnoreCase ) )
		{
			if ( _folder == null ) return;
			for ( int i = 0; i < (_wingCut > 0 ? 4 : 2); i++ )
			{
				var part = Model.Load( _folder + PartName( i ) + ".vmdl" );
				if ( part.IsValid() && !part.IsError ) Detach( mesh, part, velocity, i, true, i < trailLimit );
			}
			return;
		}
		var sections = Craft.Configuration.Rotorcraft || quality < 2 ? 2 : 4;
		for ( int i = 0; i < sections; ++i )
		{
			var section = i == 0 ? "aft" : i == 1 ? "front" : i == 2 ? "port" : "starboard";
			var model = Model.Load( $"Aircraft/wreck/{key}/{section}.vmdl" );
			if ( !model.IsValid() || model.IsError ) continue;
			Detach( mesh, model, velocity, i, true, i < trailLimit );
		}
	}

	private void Detach( ModelRenderer mesh, Model model, Vector3 velocity, int index, bool heavy, bool burning )
	{
		var center = mesh.WorldTransform.PointToWorld( model.Bounds.Center );
		var outward = (center - WorldPosition).Normal;
		var scatter = Rotation.FromYaw( index * 137.51f + WorldPosition.x ).Forward;
		var piece = new GameObject( true, heavy ? "Hull section" : "Aircraft fragment" );
		piece.NetworkMode = NetworkMode.Never;
		piece.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		piece.Tags.Add( "satellite_fx" );
		piece.WorldPosition = center;
		piece.WorldRotation = mesh.WorldRotation;
		var part = new GameObject( piece, true, "Detached panel" );
		part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		part.WorldTransform = mesh.WorldTransform;
		var copy = part.AddComponent<ModelRenderer>();
		copy.Model = model;
		copy.Tint = heavy ? new Color( .48f, .43f, .39f ) : mesh.Tint;
		var flight = piece.AddComponent<AircraftLooseRotor>();
		flight.Source = GameObject;
		flight.Drift = (heavy && Craft.Body.IsValid() && !Destroyed ? Craft.Body.GetVelocityAtPoint( center ) : velocity * (heavy ? .82f : .58f + .065f * (index % 5)))
			+ outward * (heavy ? 391f : 532f) + scatter * (heavy ? 158f : 235f)
			+ Vector3.Up * (heavy ? 164f - index * 72f : 105f + 92f * (index % 5));
		flight.Axis = (scatter + Vector3.Up * .4f).Normal;
		flight.Spin = (index % 2 == 0 ? 1f : -1f) * (heavy ? 121f + index * 26f : 205f + index * 19f);
		if ( heavy )
		{
			var size = model.Bounds.Size;
			flight.Heavy = true;
			flight.Arm = (size.x > size.y ? Vector3.Forward * size.x : Vector3.Left * size.y) * .36f;
		}
		if ( burning )
		{
			// The torn end faces the original hull centre, even as the section tumbles.
			var bounds = model.Bounds;
			var inward = index < 2 ? Vector3.Forward * (index == 0 ? 1f : -1f) * bounds.Size.x :
				Vector3.Left * (bounds.Center.y > 0 ? -1f : 1f) * bounds.Size.y;
			flight.Ignite( 1.15f + .24f * index, inward * .39f );
		}
	}

	private TimeUntil _retireIn;
	internal bool RetireWreck()
	{
		if ( !_wreckPresented || (float)_retireIn > 0f || !Networking.IsHost ) return false;
		// Survivors (e.g. god mode) must detach before the hierarchy is removed.
		var occupied = false;
		var pilot = Craft.PilotController;
		if ( pilot.IsValid() ) { Craft.EjectPilot( pilot ); occupied = true; }
		foreach ( var seat in GetComponentsInChildren<AircraftPassengerSeat>( true ) )
		{
			var rider = seat.Rider();
			if ( !rider.IsValid() ) continue;
			using ( Rpc.FilterInclude( rider.Network.Owner ) ) seat.Eject( rider );
			occupied = true;
		}
		if ( occupied || GetComponentInChildren<Player>( true ).IsValid() )
		{
			_retireIn = .35f;
			return false;
		}
		GameObject.Destroy();
		return true;
	}

	private void UpdateFailure()
	{
		Destroyed |= HullHealth <= (Craft.IsValid() && Craft.Configuration.Rotorcraft ? .10f : .02f);
		Burning = !Destroyed && FuelHealth < .45f && (EngineHealth < .28f || HottestMotor() >= 0);
	}

	public void Repair( float amount )
	{
		if ( !Networking.IsHost || IsProxy || Destroyed || Falling || !float.IsFinite( amount ) || amount <= 0f ) return;
		HullHealth = MathX.Clamp( HullHealth + amount * .45f, 0f, 1f );
		RestoreParts( amount );
		EngineHealth = MathX.Clamp( EngineHealth + amount, 0f, 1f );
		ControlsHealth = MathX.Clamp( ControlsHealth + amount, 0f, 1f );
		LiftHealth = MathX.Clamp( LiftHealth + amount, 0f, 1f );
		FuelHealth = MathX.Clamp( FuelHealth + amount, 0f, 1f );
		AbilityHealth = MathX.Clamp( AbilityHealth + amount, 0f, 1f );
		UpdateFailure();
	}
}
