using Sandbox;

// Owner-local early lifecycle recovery. Native Player.OnParentDestroy detaches the
// player before the aircraft's delayed OnDestroy can reliably find its occupants.
// Keep this component on the player itself: no polling, vehicle RPC or global manager.
public sealed class AircraftSeatSafety : Component
{
	private PlayerController _controller;
	private bool _armed;
	private bool _restoreBody;
	private bool _restoreCollider;
	public bool Armed => _armed;
	public int RecoveryCount { get; private set; }

	// Call from an allowed aircraft CanEnter on the local owner, before native Sit.
	// Repeated preview/transfer checks preserve the state captured before the first Sit.
	public static void Arm( PlayerController controller )
	{
		if ( !controller.IsValid() ) return;
		var player = controller.GetComponent<Player>( true );
		if ( !player.IsValid() || !player.IsLocalPlayer ) return;
		var safety = controller.GetComponent<AircraftSeatSafety>( true );
		if ( !safety.IsValid() ) safety = controller.GameObject.Components.Create<AircraftSeatSafety>( true );
		safety.Flags |= ComponentFlags.Hidden | ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
		safety.Capture( controller );
		// Capture the pre-seat camera state before native Sit can consume a View press.
		AircraftSeatLock.Ensure( player );
	}

	private void Capture( PlayerController controller )
	{
		_controller = controller;
		if ( !_armed )
		{
			// A first Arm during a transfer may see the native Sit-disabled body.
			// In that case normal locomotion is the state to recover after losing the seat.
			var seated = false;
			for ( var parent = controller.GameObject.Parent; parent.IsValid(); parent = parent.Parent )
				if ( parent.GetComponent<BaseChair>( true ).IsValid() ) { seated = true; break; }
			_restoreBody = seated || (controller.Body.IsValid() && controller.Body.Enabled);
			_restoreCollider = seated || (controller.ColliderObject.IsValid() && controller.ColliderObject.Enabled);
		}
		_armed = true;
	}

	public override void OnParentDestroy()
	{
		base.OnParentDestroy();
		if ( !_armed || !_controller.IsValid() ) return;
		var player = _controller.GetComponent<Player>( true );
		if ( !player.IsValid() || !player.IsLocalPlayer ) return;
		_armed = false;
		// This callback concerns the player's current parent, not a remembered vehicle.
		// Moving to another live seat does not invoke it, so it cannot undo a later Sit.
		_controller.GameObject.SetParent( null, true );
		if ( _controller.Body.IsValid() ) _controller.Body.Enabled = _restoreBody;
		if ( _controller.ColliderObject.IsValid() ) _controller.ColliderObject.Enabled = _restoreCollider;
		RecoveryCount++;
	}
}
