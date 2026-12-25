using Sandbox;

// Existing enum values and prefab slugs are the serialized compatibility contract.
// User-facing identity comes from the named profiles below.
public enum AircraftKind { Ka50, Ka27M, Fighter1, Fighter2, Fighter3, Bomber }
public enum AircraftDifficulty { Arcade, Realistic, Hardcore }

// All numbers describe fictional Sandbox handling, in engine inches, seconds and kilograms.
public sealed class AircraftConfiguration
{
	public string Name { get; set; }
	public string Id { get; set; }
	public string Category { get; set; }
	public string Role { get; set; }
	public string CombatStyle { get; set; }
	public bool Rotorcraft { get; set; }
	public float Mass { get; set; }
	public float HullDurability { get; set; } = 1050f;
	public Vector3 Inertia { get; set; }
	public float MaxSpeed { get; set; }
	public int SeatCount { get; set; }
	public float GearHeight { get; set; } = 24f;
	public float ChaseDistance { get; set; }
	public Vector3 CockpitOffset { get; set; }
	public float InputResponse { get; set; }
	public float SpoolUp { get; set; }
	public float SpoolDown { get; set; }
	public float FuelBurn { get; set; }
	public float MaxTilt { get; set; }
	public float YawRate { get; set; }
	public float PitchRate { get; set; }
	public float RollRate { get; set; }
	public float AngularResponse { get; set; }
	public float AngularDamping { get; set; }
	public float Drag { get; set; }
	public float ThrustAcceleration { get; set; }
	public float StallSpeed { get; set; }
	public float LiftSpeed { get; set; }
	public float AudioPitch { get; set; }

	// Return a fresh profile to a controller, which caches it per Kind. A readonly
	// static object array survives Breen hotload and can retain obsolete dimensions.
	public static AircraftConfiguration For( AircraftKind kind ) => kind switch
	{
		AircraftKind.Ka50 => new AircraftConfiguration { Name = "Ka-52", Id = "ka50", Category = "Helicopters", Role = "Attack helicopter", CombatStyle = "Precision cannon and three-round rocket salvos", Rotorcraft = true, Mass = 4200f, HullDurability = 1050f, Inertia = new Vector3( 8973000f, 83760000f, 86083000f ), MaxSpeed = 850f, SeatCount = 2, GearHeight = 44.6f, ChaseDistance = 760f, CockpitOffset = new Vector3( 99f, 0f, 67f ), InputResponse = 2.8f, SpoolUp = 0.14f, SpoolDown = .13f, FuelBurn = .012f, MaxTilt = 27f, YawRate = 36f, PitchRate = 23f, RollRate = 30f, AngularResponse = 3.8f, AngularDamping = 3.5f, Drag = .12f, ThrustAcceleration = 1.65f, AudioPitch = 1.07f },
		AircraftKind.Ka27M => new AircraftConfiguration { Name = "Ka-27M", Id = "ka27m", Category = "Helicopters", Role = "Utility helicopter", CombatStyle = "Area containment and nearby subsystem recovery", Rotorcraft = true, Mass = 7600f, HullDurability = 1350f, Inertia = new Vector3( 24508000f, 134974000f, 139146000f ), MaxSpeed = 650f, SeatCount = 4, GearHeight = 44.8f, ChaseDistance = 800f, CockpitOffset = new Vector3( 123f, 0f, 50f ), InputResponse = 1.6f, SpoolUp = 0.105f, SpoolDown = .085f, FuelBurn = .016f, MaxTilt = 21f, YawRate = 27f, PitchRate = 17f, RollRate = 23f, AngularResponse = 3.0f, AngularDamping = 3.3f, Drag = .17f, ThrustAcceleration = 1.5f, AudioPitch = .84f },
		AircraftKind.Fighter1 => new AircraftConfiguration { Name = "F/A-18F Super Hornet", Id = "f22_raptor", Category = "Fighters", Role = "Agile interceptor", CombatStyle = "Rapid narrow fire and fast precision darts", Mass = 5600f, HullDurability = 650f, Inertia = new Vector3( 33431000f, 192646000f, 218598000f ), MaxSpeed = 5400f, SeatCount = 2, GearHeight = 80f, ChaseDistance = 1050f, CockpitOffset = new Vector3( 200f, 0f, 50f ), InputResponse = 3.4f, SpoolUp = 0.175f, SpoolDown = .2f, FuelBurn = .018f, YawRate = 20f, PitchRate = 34f, RollRate = 81f, AngularResponse = 3.2f, AngularDamping = 1.8f, Drag = .13f, ThrustAcceleration = 158f, StallSpeed = 530f, LiftSpeed = 680f, AudioPitch = 1.12f },
		AircraftKind.Fighter2 => new AircraftConfiguration { Name = "Dassault Rafale", Id = "rafale", Category = "Fighters", Role = "Multirole fighter", CombatStyle = "Balanced cannon, paired strikes and inertial area drops", Mass = 8800f, HullDurability = 1050f, Inertia = new Vector3( 31561000f, 195464000f, 213320000f ), MaxSpeed = 5150f, SeatCount = 2, GearHeight = 48f, ChaseDistance = 900f, CockpitOffset = new Vector3( 150f, 0f, 25f ), InputResponse = 2.6f, SpoolUp = 0.163f, SpoolDown = .16f, FuelBurn = .022f, YawRate = 18f, PitchRate = 31f, RollRate = 69f, AngularResponse = 2.9f, AngularDamping = 1.9f, Drag = .14f, ThrustAcceleration = 148f, StallSpeed = 590f, LiftSpeed = 760f, AudioPitch = 1f },
		AircraftKind.Fighter3 => new AircraftConfiguration { Name = "Sukhoi Su-35", Id = "su35", Category = "Fighters", Role = "Heavy strike fighter", CombatStyle = "Heavy area projectile and wide five-round volley", Mass = 14500f, HullDurability = 1450f, Inertia = new Vector3( 107121000f, 688463000f, 766777000f ), MaxSpeed = 5620f, SeatCount = 2, GearHeight = 96f, ChaseDistance = 1200f, CockpitOffset = new Vector3( 225f, 0f, 66f ), InputResponse = 1.8f, SpoolUp = 0.132f, SpoolDown = .11f, FuelBurn = .027f, YawRate = 16f, PitchRate = 26f, RollRate = 52f, AngularResponse = 2.55f, AngularDamping = 2f, Drag = .15f, ThrustAcceleration = 162f, StallSpeed = 620f, LiftSpeed = 810f, AudioPitch = .87f },
		_ => new AircraftConfiguration { Name = "Tupolev Tu-95M", Id = "tu160", Category = "Bomber", Role = "Strategic bomber", CombatStyle = "Six-drop carpet pattern and sustained suppression grid", Mass = 29000f, HullDurability = 1800f, Inertia = new Vector3( 2635163000f, 8349711000f, 10723425000f ), MaxSpeed = 1380f, SeatCount = 5, GearHeight = 90f, ChaseDistance = 2800f, CockpitOffset = new Vector3( 757f, 23f, 128f ), InputResponse = 1.1f, SpoolUp = .132f, SpoolDown = .065f, FuelBurn = .033f, YawRate = 9f, PitchRate = 14f, RollRate = 24f, AngularResponse = 1.95f, AngularDamping = 2.2f, Drag = .16f, ThrustAcceleration = 226f, StallSpeed = 456f, LiftSpeed = 563f, AudioPitch = .7f },
	};
}

