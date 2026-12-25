using Sandbox;

public sealed class SatelliteTabletModel : Component
{
	private const string ModelDirectory = "models/satellite_support/terminal_laptop/";
	// Both the glass mesh and WorldPanel use the FBX screen center relative to the hinge.
	internal const float ScreenCenterZ = 4.774f;

	// The pickup carries actual meshes so the spawn menu can render the open
	// laptop before scripts run. Close it to fit its collider on the ground.
	[Property] public GameObject PickupHinge { get; set; }
	[Property] public GameObject DisplayTemplate { get; set; }
	[Property] public TacticalTabletAnimation ViewAnimation { get; set; }
	public GameObject LaptopSurface { get; private set; }

	protected override void OnStart() => EnsureCreated();

	public bool EnsureCreated()
	{
		if ( LaptopSurface.IsValid() ) return true;
		if ( PickupHinge.IsValid() )
		{
			LaptopSurface = PickupHinge;
			LaptopSurface.LocalRotation = Rotation.FromPitch( -90f );
			return true;
		}
		var chassis = Model.Load( ModelDirectory + "terminal_base.vmdl" );
		var lid = Model.Load( ModelDirectory + "terminal_lid.vmdl" );
		var glass = Model.Load( ModelDirectory + "terminal_glass.vmdl" );
		if ( !chassis.IsValid() || chassis.IsError || !lid.IsValid() || lid.IsError || !glass.IsValid() || glass.IsError )
		{
			Log.Warning( $"Satellite support: could not load the terminal models from {ModelDirectory}." );
			return false;
		}

		AddPart( GameObject, chassis, "Field terminal / alloy deck and carry handle", Vector3.Zero );
		var hinge = new GameObject( GameObject, true, "Laptop hinge" );
		hinge.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		hinge.LocalPosition = new Vector3( 3.35f, 0f, 0.72f );
		hinge.LocalRotation = Rotation.FromPitch( -90f );
		AddPart( hinge, lid, "Monitor housing", Vector3.Zero );
		AddPart( hinge, glass, "Monitor glass", new Vector3( -0.258f, 0f, ScreenCenterZ ) );
		LaptopSurface = hinge;
		return true;
	}

	private static void AddPart( GameObject parent, Model model, string name, Vector3 position )
	{
		var part = new GameObject( parent, true, name );
		part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		part.LocalPosition = position;
		part.AddComponent<ModelRenderer>().Model = model;
	}
}
