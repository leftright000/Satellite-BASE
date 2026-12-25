using Sandbox.UI;
using Sandbox;

[Title( "Aircraft Passenger Seat" ), Icon( "airline_seat_recline_normal" )]
public sealed class AircraftPassengerSeat : BaseChair
{
	[Property] public AircraftController Aircraft { get; set; }
	private TimeUntil _actionIn;
	private GameObject _display;
	private AircraftRoster _crew;
	private void UpdateRoster( bool local )
	{
		if ( !local || !Aircraft.IsValid() )
		{
			if ( _display.IsValid() ) _display.Destroy();
			_crew = null;
			return;
		}
		if ( !_display.IsValid() )
		{
			_display = new GameObject( GameObject, true, "Passenger list" );
			_display.NetworkMode = NetworkMode.Never;
			_display.Flags |= GameObjectFlags.NotSaved;
			_display.Components.Create<ScreenPanel>().ZIndex = 22;
		}
		_crew ??= _display.GetComponent<ScreenPanel>().GetPanel()?.AddChild<AircraftRoster>();
		_crew?.RefreshCrew( Aircraft );
	}
	private Vector2 _look;
	private PlayerController _viewer;
	private SatelliteCrewGun _station;
	public override Transform CalculateEyeTransform( PlayerController player )
	{
		if ( !_station.IsValid() ) _station = GetComponent<SatelliteCrewGun>();
		if ( _station.IsValid() && _station.Vehicle.IsValid() ) return _station.CurrentOptics();
		if ( !EyePosition.IsValid() ) return base.CalculateEyeTransform( player );
		return new Transform( EyePosition.WorldPosition, EyePosition.WorldRotation * Rotation.From( _look.y, _look.x, 0 ) );
	}

	private PlayerController _reservedPassenger;
	private TimeUntil _reservation;
	protected override void OnStart()
	{
		base.OnStart();
		AllowWeapons = false;
	}
	public override bool CanEnter( PlayerController player )
	{
		if ( !Aircraft.IsValid() || !Aircraft.CanBoard( player ) || !Available( player ) ) return false;
		AircraftSeatSafety.Arm( player );
		if ( Networking.IsHost && Rpc.Caller is not null && player.Network.Owner == Rpc.Caller ) return ReserveSeat( player );
		return true;
	}
	public bool ReserveSeat( PlayerController player )
	{
		if ( !Networking.IsHost || !player.IsValid() || !Enabled || !GameObject.Enabled || !SeatPosition.IsValid() || !SeatPosition.Enabled ||
			Rider().IsValid() || !Aircraft.IsValid() || !Aircraft.Damage.IsValid() || Aircraft.Damage.Destroyed || (!Aircraft.ContainsRider( player ) && !Aircraft.CanBoard( player )) ||
			(_reservedPassenger.IsValid() && _reservedPassenger != player && (float)_reservation > 0f) ) return false;
		_reservedPassenger = player;
		_reservation = 3f;
		return true;
	}
	public override bool CanLeave( PlayerController player ) => player.IsValid() && player == Rider() && Aircraft.IsValid() && Aircraft.CanDisembark;
	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) return;
		if ( !_viewer.IsValid() && !_display.IsValid() && SeatPosition.IsValid() && SeatPosition.Children.Count == 0 ) return;
		var occupant = Rider();
		if ( Networking.IsHost && occupant.IsValid() ) { _reservedPassenger = null; _reservation = 0f; }
		if ( occupant != _viewer ) { _viewer = occupant; _look = Vector2.Zero; }
		var player = occupant.IsValid() ? occupant.GetComponent<Player>() : null;
		UpdateRoster( player.IsValid() && player.IsLocalPlayer );
		if ( !player.IsValid() || !player.IsLocalPlayer ) return;
		AircraftSeatLock.Ensure( player );
		if ( Mouse.Visible || Input.Suppressed ) return;
		if ( !_station.IsValid() )
		{
			var delta = Input.UsingController ? new Vector2( -Input.AnalogLook.yaw, Input.AnalogLook.pitch ) : Input.MouseDelta * .135f;
			_look.x = MathX.Clamp( _look.x - delta.x, -110f, 110f );
			_look.y = MathX.Clamp( _look.y + delta.y, -68f, 65f );
		}
		var number = NumberKey();
		if ( number > 0 ) SeatAction( number );
		else if ( AircraftPreferences.Pressed( 15 ) ) SeatAction( 0 );
		else if ( AircraftPreferences.Pressed( 13 ) ) SeatAction( -1 );
	}

	public PlayerController Rider()
	{
		var rider = GetOccupant();
		if ( rider.IsValid() ) return rider;
		if ( SeatPosition.IsValid() )
			foreach ( var candidate in SeatPosition.GetComponentsInChildren<PlayerController>( true ) )
				if ( candidate.GameObject.Parent == SeatPosition ) return candidate;
		return null;
	}
	public bool Available( PlayerController requester = null ) => Enabled && GameObject.Enabled && SeatPosition.IsValid() && SeatPosition.Enabled &&
		!Rider().IsValid() && (!_reservedPassenger.IsValid() || _reservedPassenger == requester || (float)_reservation <= 0f);

	public override Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		if ( !Aircraft.IsValid() || !e.Source.IsValid() ) return null;
		var pc = e.Source.GameObject.GetComponentInParent<PlayerController>( true );
		if ( !Aircraft.CanBoard( pc ) || !Available( pc ) ) return null;
		return new Component.IPressable.Tooltip( TooltipTitle, TooltipIcon, $"Enter passenger seat {Number( Aircraft, this )}", true, this );
	}
	public static int NumberKey()
	{
		for ( int i = 1; i <= 9; i++ )
			if ( Input.Keyboard.Pressed( $"{i}" ) ) return i;
		return 0;
	}
	public static int Number( AircraftController craft, BaseChair target )
	{
		if ( target == craft ) return 1;
		int n = 1;
		foreach ( var seat in craft.GetComponentsInChildren<AircraftPassengerSeat>() )
		{
			n++;
			if ( seat == target ) return n;
		}
		return -1;
	}

	[Rpc.Host]
	private void SeatAction( int number )
	{
		var pc = Rider();
		var player = pc?.GetComponent<Player>();
		if ( !player.IsValid() || player.Health <= 0f || Rpc.Caller is null || player.Network.Owner != Rpc.Caller ||
			(float)_actionIn > 0f || !Aircraft.IsValid() ) return;
		_actionIn = .25f;
		if ( number >= 0 ) { Transfer( Aircraft, this, pc, number ); return; }
		if ( !Aircraft.CanDisembark ) return;
		using ( Rpc.FilterInclude( player.Network.Owner ) ) Eject( pc );
	}

	public static void Transfer( AircraftController craft, AircraftPassengerSeat from, PlayerController pc, int number )
	{
		if ( !Networking.IsHost || !craft.IsValid() || !pc.IsValid() || !craft.Damage.IsValid() || craft.Damage.Destroyed ||
			!craft.ContainsRider( pc ) || number < 0 || number > 9 ) return;
		if ( from.IsValid() ? from.Aircraft != craft || from.Rider() != pc : craft.PilotController != pc ) return;
		BaseChair destination = null;
		if ( from.IsValid() && (number == 1 || number == 0) && craft.ReservePilotSeat( pc ) ) destination = craft;
		if ( !destination.IsValid() )
		{
			int slot = 1;
			foreach ( var seat in craft.GetComponentsInChildren<AircraftPassengerSeat>() )
			{
				slot++;
				if ( seat == from || (number != 0 && number != slot) || !seat.ReserveSeat( pc ) ) continue;
				destination = seat;
				break;
			}
		}
		if ( !destination.IsValid() ) return;
		if ( from.IsValid() )
		{
			from._reservedPassenger = null;
			from._reservation = 0f;
			using ( Rpc.FilterInclude( pc.Network.Owner ) ) from.Eject( pc );
		}
		else craft.EjectPilot( pc );
		using ( Rpc.FilterInclude( pc.Network.Owner ) ) destination.Sit( pc );
	}
}
