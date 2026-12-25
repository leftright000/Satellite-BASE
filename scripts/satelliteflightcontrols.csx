using Sandbox;

// Older prefab scripts still read these 14 actions. Their bindings are the same
// slots as in Air controls; there is deliberately no second settings writer/page.
internal static class SatelliteFlightControls
{
	internal static string Key( int action ) => AircraftPreferences.Key( action );
	internal static bool Down( int action ) => Input.Keyboard.Down( Key( action ) );
	internal static bool Pressed( int action ) => Input.Keyboard.Pressed( Key( action ) );
}
