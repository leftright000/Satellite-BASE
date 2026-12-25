using Sandbox;
using Sandbox.UI;

public sealed class SatelliteFlightHud : Panel
{
	private static Color Green() => new Color( .65f, 1f, .68f );
	private readonly Label _flight;
	private readonly Label _stores;
	private readonly Label _help;
	private readonly Panel _sight;
	private TimeUntil _telemetry;

	public SatelliteFlightHud()
	{
		Style.Width = Length.Percent( 100 );
		Style.Height = Length.Percent( 100 );
		Style.PointerEvents = PointerEvents.None;
		_flight = Display( 5, 8 );
		_stores = Display( 5, 13 );
		_help = Display( 5, 86 );
		_help.Style.FontSize = 15;
		_sight = AddChild<Panel>();
		_sight.Style.Position = PositionMode.Absolute;
		_sight.Style.Width = 1;
		_sight.Style.Height = 1;
		Bar( -20, -1, 12, 2 );
		Bar( 9, -1, 12, 2 );
		Bar( -1, -13, 2, 7 );
		Bar( -1, 7, 2, 7 );
		Bar( -1, -1, 2, 2 );
	}

	private Label Display( float left, float top )
	{
		var label = AddChild<Label>();
		label.Style.Position = PositionMode.Absolute;
		label.Style.Left = Length.Percent( left );
		label.Style.Top = Length.Percent( top );
		label.Style.FontSize = 20;
		label.Style.FontWeight = 700;
		label.Style.FontColor = Green();
		label.Style.BackgroundColor = new Color( .025f, .06f, .04f, .8f );
		label.Style.Padding = 6;
		return label;
	}

	private void Bar( float left, float top, float width, float height )
	{
		var bar = _sight.AddChild<Panel>();
		bar.Style.Position = PositionMode.Absolute;
		bar.Style.Left = left;
		bar.Style.Top = top;
		bar.Style.Width = width;
		bar.Style.Height = height;
		bar.Style.BackgroundColor = Green();
	}

	internal void UpdateAircraft( SatelliteAircraft aircraft )
	{
		if ( (float)_telemetry > 0f ) return;
		_telemetry = .10f;
		var altitude = aircraft.Altitude;
		var alt = altitude < 0f ? "—" : $"{altitude:0} m";
		var mode = !aircraft.EngineOn ? "ENGINE OFF" : aircraft.Spool < .96f ? "STARTING" : aircraft.HoverOn ? "HOVER" : "FLIGHT";
		_flight.Text = $"{aircraft.TooltipTitle.ToUpperInvariant()}   |   {mode}   |   AGL {alt}   |   {aircraft.Speed * .09144f:0} km/h   |   PWR {aircraft.Power * 100f:0}%";
		if ( !aircraft.HasWeapons )
		{
			_stores.Text = "";
			_help.Text = $"{SatelliteFlightControls.Key( 0 )} ENGINE    {SatelliteFlightControls.Key( 9 )} HOVER    {SatelliteFlightControls.Key( 12 )} VIEW    {SatelliteFlightControls.Key( 13 )} EXIT (GROUNDED)";
			return;
		}
		var store = aircraft.Weapon switch
		{
			SatelliteAirWeapon.MachineGun => "MACHINE GUN",
			SatelliteAirWeapon.Cannon => "CANNON",
			SatelliteAirWeapon.Rockets => "ROCKETS",
			_ => "BOMBS"
		};
		_stores.Text = $"{store}  /  {aircraft.Ammo:000}";
		_help.Text = $"{SatelliteFlightControls.Key( 0 )} ENGINE    {SatelliteFlightControls.Key( 10 )} WEAPON    {SatelliteFlightControls.Key( 11 )} FIRE    {SatelliteFlightControls.Key( 12 )} VIEW    {SatelliteFlightControls.Key( 13 )} EXIT (GROUNDED)";
	}

	internal void SetSight( Vector2 uv, bool behind )
	{
		_sight.Style.Display = behind || uv.x < .01f || uv.x > .99f || uv.y < .01f || uv.y > .99f ? DisplayMode.None : DisplayMode.Flex;
		_sight.Style.Left = Length.Percent( uv.x * 100f );
		_sight.Style.Top = Length.Percent( uv.y * 100f );
	}
}
