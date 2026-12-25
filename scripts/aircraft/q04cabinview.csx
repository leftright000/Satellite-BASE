using Sandbox;

// Hide this aircraft's exterior glazing only for its local pilot.
public sealed class Q04CabinView : Component, Local.IPlayerEvents
{
	[Property] public GameObject Shell { get; set; }
	[Property] public GameObject LeftTint { get; set; }
	[Property] public GameObject RightTint { get; set; }
	private CameraComponent _filtered;
	private string _tag;
	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera ) return;
		var craft = GameObject.GetComponent<AircraftController>();
		var pilot = craft.IsValid() ? craft.Pilot : null;
		var display = pilot.IsValid() && pilot.IsLocalPlayer && pilot.Health > 0f ? craft.GetComponentInChildren<AircraftCameraSettings>() : null;
		if ( !Shell.IsValid() || !display.IsValid() || !display.CockpitCamera ) { ClearFilter(); return; }
		if ( camera == _filtered ) return;
		ClearFilter();
		_tag = $"q04_{GameObject.Id:N}".Substring( 0, 32 );
		Shell.Tags.Add( _tag );
		if ( LeftTint.IsValid() ) LeftTint.Tags.Add( _tag );
		if ( RightTint.IsValid() ) RightTint.Tags.Add( _tag );
		camera.RenderExcludeTags.Add( _tag );
		_filtered = camera;
	}
	private void ClearFilter()
	{
		if ( _tag is null ) return;
		if ( _filtered.IsValid() ) _filtered.RenderExcludeTags.Remove( _tag );
		if ( Shell.IsValid() ) Shell.Tags.Remove( _tag );
		if ( LeftTint.IsValid() ) LeftTint.Tags.Remove( _tag );
		if ( RightTint.IsValid() ) RightTint.Tags.Remove( _tag );
		_tag = null;
		_filtered = null;
	}
	protected override void OnDisabled() => ClearFilter();
	protected override void OnDestroy() => ClearFilter();
}
