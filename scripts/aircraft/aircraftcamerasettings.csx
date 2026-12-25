using Sandbox;

// Local-only component on the occupied aircraft's HUD root.
public sealed class AircraftCameraSettings : Component, Local.IPlayerEvents
{
	public bool CockpitCamera { get; set; }
	private CameraComponent _viewCamera;

	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera ) return;
		var craft = GameObject.Parent.GetComponent<AircraftController>();
		var pilot = craft.IsValid() ? craft.Pilot : null;
		if ( !pilot.IsValid() || !pilot.IsLocalPlayer || pilot.Health <= 0f ) { ReleaseView(); return; }
		// Both seated views use this camera. Only undo a filter this seat added.
		if ( camera != _viewCamera )
		{
			RestoreCamera();
			if ( !camera.RenderExcludeTags.Has( "viewmodel" ) )
			{
				camera.RenderExcludeTags.Add( "viewmodel" );
				_viewCamera = camera;
			}
		}
		// The native player camera runs after Update; set the vehicle FOV here.
		camera.FovAxis = CameraComponent.Axis.Horizontal;
		camera.FieldOfView = AircraftPreferences.Current.CameraFov;
		// The selected view changes before the camera swaps at the fade midpoint.
		craft.UpdatePilotHud( CockpitCamera );
	}
	private void RestoreCamera()
	{
		if ( _viewCamera.IsValid() ) _viewCamera.RenderExcludeTags.Remove( "viewmodel" );
		_viewCamera = null;
	}
	private void ReleaseView()
	{
		RestoreCamera();
	}
	protected override void OnDisabled() => ReleaseView();
	protected override void OnDestroy() => ReleaseView();
}
