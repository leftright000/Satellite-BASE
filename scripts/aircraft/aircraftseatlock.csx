using Sandbox;

// Owner-local camera guard while an aircraft seat holds the player.
// Native PlayerController would otherwise toggle ThirdPerson on the View key (B by default).
public sealed class AircraftSeatLock : Component
{
	private Player _player;
	private PlayerController _controller;
	private bool _locked;
	private bool _captured;
	private string _savedButton = "view";
	private bool _savedThirdPerson;

	public static void Ensure( Player player )
	{
		if ( !player.IsValid() || !player.IsLocalPlayer || !player.Controller.IsValid() ) return;
		var guard = player.GetComponent<AircraftSeatLock>();
		if ( guard is null )
		{
			guard = player.Components.Create<AircraftSeatLock>( true );
			guard.Flags |= ComponentFlags.Hidden | ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
		}
		guard.Bind( player );
		if ( !guard._locked && !SeatedUnderAircraft( player ) ) guard.Capture( guard._controller );
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() ) Bind( GetComponent<Player>() );
		if ( !_player.IsValid() || !_player.IsLocalPlayer ) return;
		if ( !_controller.IsValid() || _controller != _player.Controller ) Bind( _player );

		if ( SeatedUnderAircraft( _player ) )
		{
			if ( !_locked )
			{
				// The saved state was captured before boarding. Never snapshot the camera
				// here: a View press on the boarding frame may already have toggled it.
				if ( !_captured && _controller.IsValid() )
				{
					_savedButton = string.IsNullOrEmpty( _controller.ToggleCameraModeButton ) ? "view" : _controller.ToggleCameraModeButton;
					_savedThirdPerson = false;
					_captured = true;
				}
				_locked = true;
			}
			if ( !string.IsNullOrEmpty( _controller.ToggleCameraModeButton ) ) _controller.ToggleCameraModeButton = "";
			if ( _controller.ThirdPerson ) _controller.ThirdPerson = false;
		}
		else if ( _locked ) Restore();
		else Capture( _controller );
	}

	protected override void OnDestroy()
	{
		Restore();
		base.OnDestroy();
	}

	private void Bind( Player player )
	{
		if ( !player.IsValid() || !player.IsLocalPlayer || !player.Controller.IsValid() ) return;
		_player = player;
		_controller = player.Controller;
	}

	private static bool SeatedUnderAircraft( Player player )
	{
		if ( !player.IsValid() ) return false;
		for ( var parent = player.GameObject.Parent; parent.IsValid(); parent = parent.Parent )
			if ( parent.GetComponent<AircraftController>( true ).IsValid() || parent.GetComponent<AircraftPassengerSeat>( true ).IsValid() )
				return true;
		return false;
	}

	private void Capture( PlayerController controller )
	{
		if ( controller is null ) return;
		_savedButton = string.IsNullOrEmpty( controller.ToggleCameraModeButton ) ? "view" : controller.ToggleCameraModeButton;
		_savedThirdPerson = controller.ThirdPerson;
		_captured = true;
	}

	private void Restore()
	{
		if ( !_locked ) return;
		_locked = false;
		if ( !_controller.IsValid() ) return;
		if ( string.IsNullOrEmpty( _controller.ToggleCameraModeButton ) )
			_controller.ToggleCameraModeButton = string.IsNullOrEmpty( _savedButton ) ? "view" : _savedButton;
		_controller.ThirdPerson = _savedThirdPerson;
	}
}
