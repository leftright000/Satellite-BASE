using Sandbox;

public sealed class SatelliteAircraftCamera
{
	private Vector2 _look;
	private Vector3 _position;
	private Rotation _rotation;
	private bool _initialized;
	private bool _cockpit;
	private bool _displayCockpit;
	private bool _transitioning;
	private float _transitionAt;
	private AircraftCameraSettings _presentation;

	public void Reset()
	{
		_look = Vector2.Zero;
		_position = Vector3.Zero;
		_rotation = Rotation.Identity;
		_initialized = false;
		_cockpit = false;
		_displayCockpit = false;
		_transitioning = false;
		_transitionAt = 0f;
		_presentation = null;
	}

	public Transform Calculate( AircraftController craft, PlayerController player, float dt )
	{
		var firstView = !_initialized;
		if ( firstView )
		{
			_cockpit = craft.Cockpit;
			_displayCockpit = _cockpit;
		}
		else if ( _cockpit != craft.Cockpit )
		{
			_cockpit = craft.Cockpit;
			_transitionAt = Time.Now;
			_transitioning = true;
		}
		// Moving a chase camera into the cockpit would cross the airframe and the pilot.
		// The HUD briefly obscures the view; exchange authored anchors at its black midpoint.
		var exchangeView = _transitioning && Time.Now - _transitionAt >= .12f && _displayCockpit != _cockpit;
		if ( exchangeView ) _displayCockpit = _cockpit;
		if ( _transitioning && Time.Now - _transitionAt >= .24f ) _transitioning = false;
		var looking = AircraftPreferences.Down( 14 ) && !Mouse.Visible && !Input.Suppressed;
		if ( looking )
		{
			var delta = Input.UsingController ? new Vector2( Input.AnalogLook.yaw, Input.AnalogLook.pitch ) : Input.MouseDelta * .17f;
			_look.x = MathX.Clamp( _look.x + delta.x, -145f, 145f );
			_look.y = MathX.Clamp( _look.y + delta.y, -70f, 70f );
		}
		else _look = Vector2.Lerp( _look, Vector2.Zero, 1f - MathX.ExponentialDecay( 1f, 0f, .16f, dt ) );
		var rotation = craft.WorldRotation;
		var eye = craft.EyePosition.IsValid() ? craft.EyePosition.WorldPosition : craft.WorldPosition + rotation * craft.Configuration.CockpitOffset;
		var look = Rotation.From( _look.y, -_look.x, 0f );
		var damage = craft.Damage.IsValid() ? 1f - craft.Damage.ControlEfficiency : 0f;
		var vibration = _displayCockpit ? craft.Spool * (.025f + damage * .12f) : .01f;
		var wave = Rotation.FromYaw( Time.Now * (craft.Configuration.Rotorcraft ? 1980f : 1260f) ).Forward;
		var mount = _displayCockpit && craft.EyePosition.IsValid() ? craft.EyePosition.WorldRotation : rotation;
		var desiredRotation = mount * look * Rotation.From( wave.y * vibration, 0f, wave.x * vibration );
		var desiredPosition = eye;
		if ( !_displayCockpit )
		{
			var distance = craft.Configuration.ChaseDistance * AircraftPreferences.Current.CameraDistance;
			var orbit = Rotation.From( AircraftPreferences.Current.CameraAngle + _look.y, -_look.x, 0f );
			desiredPosition = eye - rotation * orbit.Forward * distance;
			desiredRotation = Rotation.LookAt( eye + rotation * look.Forward * distance * 2f - desiredPosition, Vector3.Up );
		}
		var follow = 1f - MathX.ExponentialDecay( 1f, 0f, .115f, dt );
		// A cockpit is a rigid mount; world-space chase smoothing would leave the pilot
		// behind the panel during forward flight or a bank.
		_position = firstView || exchangeView || _displayCockpit ? desiredPosition : Vector3.Lerp( _position, desiredPosition, follow );
		_rotation = firstView || exchangeView || _displayCockpit ? desiredRotation : Rotation.Slerp( _rotation, desiredRotation, follow );
		_initialized = true;
		if ( !_presentation.IsValid() ) _presentation = craft.GetComponentInChildren<AircraftCameraSettings>();
		if ( _presentation.IsValid() ) _presentation.CockpitCamera = _displayCockpit;
		if ( _displayCockpit ) return new Transform( _position, _rotation );
		var trace = craft.Scene.Trace.Sphere( 6f, eye, _position ).IgnoreGameObjectHierarchy( craft.GameObject )
			.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( trace.Hit ) _position = trace.EndPosition + trace.Normal * 3f;
		if ( trace.StartedSolid ) _position = eye;
		return new Transform( _position, _rotation );
	}
}

