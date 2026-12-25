using Sandbox;
using Sandbox.UI;

[Title( "Satellite BASE" ), Group( "#spawnmenu.utility.group.server" ), Icon( "satellite_alt" ), Order( 20 )]
public sealed class SatelliteSettingsPage : UtilityPage
{
	public override bool IsPageVisible() => Networking.IsHost;

	// UtilityTab constructs pages just to query visibility. Build the controls
	// only when the selected page is actually mounted.
	public override void Tick()
	{
		base.Tick();
		if ( ChildrenCount > 0 || !Networking.IsHost ) return;
		AddClass( "page" );
		Style.FlexDirection = FlexDirection.Column;
		var label = AddChild<Label>();
		label.Text = "Bomb smoke duration (seconds)";
		var slider = AddChild<SliderControl>();
		slider.Min = 10f;
		slider.Max = 120f;
		slider.Step = 1f;
		slider.ShowTextEntry = true;
		slider.Value = ReadSmokeDuration();
		slider.OnValueChanged = seconds => { if ( Networking.IsHost ) Game.ActiveScene.Get<SatelliteMapSystem>().SetSmokeDuration( ClampSeconds( seconds ) ); };
	}

	internal static float ClampSeconds( float seconds ) => float.IsFinite( seconds ) ? MathX.Clamp( seconds, 10f, 120f ) : 45f;

	internal static float ReadSmokeDuration()
	{
		var map = Game.ActiveScene.Get<SatelliteMapSystem>();
		if ( map is null ) return 45f;
		var saved = map.SavedSmokeDuration();
		if ( saved > 0f ) return saved;
		return map.ActiveStation.IsValid() ? ClampSeconds( map.ActiveStation.BombSmokeSeconds ) : 45f;
	}
}
