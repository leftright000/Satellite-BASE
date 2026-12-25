using Sandbox;
using Sandbox.UI;

[Title( "Satellite BASE" ), Icon( "satellite_alt" ), Order( 2010 )]
public sealed class SatelliteEquipmentPage : BaseSpawnMenu
{
	public SatelliteEquipmentPage()
	{
		AddClass( "satellite-equipment-page" );
		_settled = 2f;
		StyleSheet.Load( "Aircraft/ui/project_menu.scss" );
	}

	// Sandbox ignores Category while searching. Where applies to both the grid
	// and searches, including when several Workshop revisions are mounted.
	internal static EntityListLocal Section( string category )
	{
		var db = StContent.Current();
		db.Ensure();
		var root = StContent.Category( category );
		return new EntityListLocal { Where = entry => db.Contains( entry ) && StContent.Within( StContent.Category( entry.Category ), root ) };
	}

	private void ListSection( string icon, string label, string category )
	{
		if ( !StContent.Current().Has( category ) ) return;
		AddOption( icon, label, () => Section( category ) );
	}

	protected override void Rebuild()
	{
		var db = StContent.Current();
		if ( !_indexed ) { _indexed = true; db.Reload(); }
		else db.Ensure();
		_catalogRevision = db.Revision;
		AddHeader( "Equipment", "inventory_2" );
		ListSection( "inventory", "Gear", "Weapon/Satellite Fire Support" );
		ListSection( "deployed_code", "Bombs", "Satellite Fire Support/Ordnance" );

		if ( db.Has( "Satellite Fire Support/Drones/FPV" ) || db.Has( "Satellite Fire Support/Drones/UAV" ) )
		{
			AddHeader( "Drones", "settings_remote" );
			ListSection( "videocam", "FPV", "Satellite Fire Support/Drones/FPV" );
			ListSection( "flight", "UAV", "Satellite Fire Support/Drones/UAV" );
		}

		if ( db.Has( "Satellite Fire Support/Transport/Tanks" ) ) AddHeader( "Tanks", "shield" );
		ListSection( "view_module", "All models", "Satellite Fire Support/Transport/Tanks" );

		AddHeader( "Ground Weapons", "landscape" );
		ListSection( "grain", "Machine Guns", "Satellite Fire Support/Ground Weapons/Machine Guns" );
		ListSection( "gps_fixed", "Mortars", "Satellite Fire Support/Ground Weapons/Mortars" );
		ListSection( "my_location", "Artillery", "Satellite Fire Support/Ground Weapons/Artillery" );
		ListSection( "radar", "Anti-Aircraft", "Satellite Fire Support/Ground Weapons/Anti-Aircraft" );

		AircraftMenu.AddTransportOptions( this );

		AddHeader( "AI Opponents", "smart_toy" );
		ListSection( "military_tech", "Hostile vehicles", "Satellite Fire Support/AI Opponents" );

		bool extensions = false;
		foreach ( var category in db.Sections )
		{
			var path = StContent.Category( category );
			bool known = false;
			foreach ( var section in StandardSections )
				if ( StContent.Within( path, section ) ) { known = true; break; }
			if ( known ) continue;
			if ( !extensions ) { extensions = true; AddHeader( "Extensions", "extension" ); }
			var label = category.Substring( category.IndexOf( '/' ) + 1 );
			AddOption( "category", label, () => new EntityListLocal { Where = entry => db.Contains( entry ) && StContent.Category( entry.Category ) == path } );
		}

		_settings = AddHeader( "Ordnance", "tune" );
		AddOption( "shield", "Tank controls", () => new AircraftPreferencesPage().ForTanks() );
		AddOption( "flight", "Flight controls", () => new AircraftPreferencesPage() );
		AddOption( "monitor_heart", "Content diagnostics", () => new StContentDiagnostics() );
		AddOption( "auto_awesome", "Explosion graphics", () => new SatelliteExplosionSettingsPage() );
	}

	// Sandbox expands new headers by default. Collapse this one only once,
	// after the native tree mounts, then respect the player's choice.
	private SpawnMenuOption _settings;
	private bool _settingsInitialized;

	private void CollapseSettingsOnFirstView()
	{
		if ( _settingsInitialized || _settings is null ) return;
		foreach ( var panel in Descendants )
		{
			if ( panel is not TreeView<SpawnMenuOption> tree ) continue;
			tree.Close( _settings );
			_settingsInitialized = true;
			break;
		}
	}

	// The native tree outlives script hotloads. Breen preserves static objects,
	// but invalidates the delegates captured by the old tree and settings pages.
	private System.Func<bool> _bindingProbe;
	private int _catalogRevision;
	private bool _indexed;
	private bool _retry = true;
	private TimeUntil _settled;
	private static readonly string[] StandardSections = new string[]
	{
		"weapon/satellite fire support",
		"satellite fire support/ordnance",
		"satellite fire support/drones/fpv",
		"satellite fire support/drones/uav",
		"satellite fire support/transport/tanks",
		"satellite fire support/ground weapons/machine guns",
		"satellite fire support/ground weapons/mortars",
		"satellite fire support/ground weapons/artillery",
		"satellite fire support/ground weapons/anti-aircraft",
		"satellite fire support/ai opponents",
		"satellite fire support/transport/air/helicopters",
		"satellite fire support/transport/air/fighters",
		"satellite fire support/transport/air/bomber",
	};
	private TimeUntil _checkBinding;

	public override void Tick()
	{
		if ( _bindingProbe is null || (float)_checkBinding <= 0f )
		{
			_checkBinding = .25f;
			var valid = false;
			try { valid = _bindingProbe is not null && _bindingProbe(); }
			catch ( System.Exception ) { valid = false; }
			if ( _retry && (float)_settled <= 0f )
			{
				_retry = false;
				StContent.Current().Reload();
			}
			if ( !valid || _catalogRevision != StContent.Current().Revision )
			{
				RebuildOptions();
				_bindingProbe = () => true;
			}
		}
		base.Tick();
		CollapseSettingsOnFirstView();
	}

	public override void OnHotloaded()
	{
		base.OnHotloaded();
		StContent.Current().Reload();
		_bindingProbe = null;
	}
}
