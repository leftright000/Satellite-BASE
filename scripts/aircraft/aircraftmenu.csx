using Sandbox;

// Transport is a section of the project menu, never a separate ISpawnMenuTab.
public static class AircraftMenu
{
	public static void AddTransportOptions( BaseSpawnMenu menu )
	{
		menu.AddHeader( "Air", "flight" );
		menu.AddOption( "helicopter", "Helicopters", () => SatelliteEquipmentPage.Section( "Satellite Fire Support/Transport/Air/Helicopters" ) );
		menu.AddOption( "flight", "Fighters", () => SatelliteEquipmentPage.Section( "Satellite Fire Support/Transport/Air/Fighters" ) );
		menu.AddOption( "flight_takeoff", "Bomber", () => SatelliteEquipmentPage.Section( "Satellite Fire Support/Transport/Air/Bomber" ) );
	}
}
