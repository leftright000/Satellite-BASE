using Sandbox;
using Sandbox.UI;

// Only installed on a stock, otherwise invulnerable vehicle after a mount hits it.
public sealed class SatelliteVehicleArmor : Component
{
	private int _remaining = 600;
	private TimeUntil _retry;

	internal void Strike( int kind, GameObject attacker, Vector3 point )
	{
		if ( !Networking.IsHost || _remaining <= 0 ) return;
		var local = WorldRotation.Inverse * (point - WorldPosition);
		bool wheel = local.z < 21f && local.y * local.y > 784f;
		string zone = wheel ? (local.y > 0f ? "LEFT WHEEL" : "RIGHT WHEEL") : local.x > 36f ? "ENGINE" : "BODY";
		var points = kind == 4 ? 65 : kind >= 2 ? 600 : kind == 1 ? 100 : 12;
		if ( points < 600 ) points = (int)(points * (wheel ? .65f : local.x > 36f ? 1.35f : 1f));
		if ( points > _remaining ) points = _remaining;
		_remaining -= points;
		Feedback( attacker, zone, points, _remaining / 600f, _remaining <= 0 );
		if ( _remaining > 0 ) return;
		AircraftEffects.Present( Scene, WorldPosition, SatelliteFx.BombImpact, 6f, 112f, audioOverride: "airframe_wreck", ignoreHull: GameObject );
		foreach ( var seat in GetComponentsInChildren<BaseChair>( true ) )
		{
			var rider = seat.GetOccupant();
			if ( !rider.IsValid() ) continue;
			var player = rider.GetComponent<Player>();
			if ( !player.IsValid() ) continue;
			var blast = new DamageInfo( 150f, attacker, GameObject ) { Origin = WorldPosition, Position = player.WorldPosition };
			blast.Tags.Add( "explosion" );
			player.OnDamage( blast );
		}
	}

	private void Feedback( GameObject attacker, string zone, float lost, float fraction, bool fatal )
	{
		if ( !attacker.IsValid() || lost <= 0f ) return;
		var shooter = attacker.GetComponentInParent<Player>( true );
		if ( !shooter.IsValid() ) return;
		if ( shooter.IsLocalPlayer ) SatelliteHitDisplay.Show( shooter, GameObject, zone, lost, fraction, fatal );
		else if ( shooter.Network.Owner is not null )
		{
			using ( Rpc.FilterInclude( shooter.Network.Owner ) ) ConfirmDamage( shooter, zone, lost, fraction, fatal );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ConfirmDamage( Player shooter, string zone, float lost, float fraction, bool fatal )
	{
		SatelliteHitDisplay.Show( shooter, GameObject, zone, lost, fraction, fatal );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _remaining > 0 || _retry > 0f ) return;
		_retry = .25f;
		var occupied = false;
		foreach ( var seat in GetComponentsInChildren<BaseChair>( true ) )
		{
			var rider = seat.GetOccupant();
			if ( !rider.IsValid() ) continue;
			occupied = true;
			using ( Rpc.FilterInclude( rider.Network.Owner ) ) seat.Eject( rider );
		}
		if ( !occupied && !GetComponentInChildren<Player>( true ).IsValid() ) GameObject.Destroy();
	}
}

// One local receipt for the shooter's last burst. Never parent UI to a networked player.
public sealed class SatelliteHitDisplay : Component
{
	private GameObject _victim;
	private string _zone;
	private float _total;
	private TimeUntil _hide;
	private Label _line;

	public static void Show( Player shooter, GameObject victim, string zone, float lost, float fraction, bool fatal )
	{
		if ( !shooter.IsValid() || !shooter.IsLocalPlayer ) return;
		foreach ( var display in shooter.Scene.GetAllComponents<SatelliteHitDisplay>() )
		{
			display.Record( victim, zone, lost, fraction, fatal );
			return;
		}
		var go = new GameObject( true, "ST hit confirmation" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.NetworkMode = NetworkMode.Never;
		var panel = go.Components.Create<ScreenPanel>();
		panel.ZIndex = 80;
		var receipt = go.Components.Create<SatelliteHitDisplay>();
		receipt._line = panel.GetPanel()?.AddChild<Label>();
		if ( receipt._line is null ) { go.Destroy(); return; }
		var style = receipt._line.Style;
		style.Position = PositionMode.Absolute;
		style.Left = Length.Percent( 55 );
		style.FontFamily = "Roboto Mono"; style.FontSize = 14; style.FontWeight = 700;
		style.Set( "text-shadow", "0 1px 3px #000000" );
		style.PointerEvents = PointerEvents.None;
		receipt.Record( victim, zone, lost, fraction, fatal );
	}
	private void Record( GameObject victim, string zone, float lost, float fraction, bool fatal )
	{
		if ( _victim != victim || _zone != zone || _hide < .85f ) _total = 0f;
		_victim = victim; _zone = zone; _total += lost; _hide = 1.65f;
		string state = fatal ? "DESTROYED" : fraction <= .2f ? "CRITICAL" : fraction <= .52f ? "HEAVY" : fraction < .85f ? "DAMAGED" : "LIGHT";
		_line.Text = $"{zone}   -{(_total < 1f ? 1f : _total):0} HP   {state}";
		_line.Style.FontColor = fatal || fraction <= .2f ? new Color( 1f, .52f, .28f ) : new Color( .54f, 1f, .62f );
	}
	protected override void OnUpdate()
	{
		if ( _hide <= 0f ) { GameObject.Destroy(); return; }
		if ( _line is null ) return;
		_line.Style.Opacity = MathX.Clamp( (float)_hide * 2f, 0f, 1f );
		_line.Style.Top = Length.Percent( 57f + (float)_hide * 1.2f );
	}
}
