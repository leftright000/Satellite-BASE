using Sandbox;
using Sandbox.UI;

// Local flight instruments stay readable even if the physical panel is out of view.
public sealed class AircraftHUD : Panel
{
	private bool _cockpit;
	private TimeUntil _fade;
	private TimeUntil _shotPulse;
	private int _observedSelection = -1;
	private float _observedReadyAt;
	private readonly Panel _transition;
	private readonly Panel _overlay;
	private Panel _sight, _offGlass;
	private Panel _frame, _throttleLevel;
	private Label _heading;

	private Label _speed, _vertical, _height;
	private Label _weaponName;
	private Panel _readout;
	private Label _ammo;
	private Panel _ammoFill;
	private Label _status, _gearLabel, _burner;
	private AircraftRoster _roster;
	private TimeUntil _nextTelemetry;
	private static Color Green() => new Color(  .32f, 1f, .79f );

	public AircraftHUD()
	{
		Style.Width = Length.Percent( 100 ); Style.Height = Length.Percent( 100 );
		Style.PointerEvents = PointerEvents.None;
		Style.BackgroundColor = Color.Transparent;
		Style.Display = DisplayMode.Flex;
		_transition = AddChild<Panel>();
		_transition.Style.Position = PositionMode.Absolute;
		_transition.Style.Width = Length.Percent( 100 ); _transition.Style.Height = Length.Percent( 100 );
		_transition.Style.BackgroundColor = Color.Black; _transition.Style.Display = DisplayMode.None;
		_overlay = AddChild<Panel>();
		_overlay.Style.Position = PositionMode.Absolute;
		_overlay.Style.Width = Length.Percent( 100 ); _overlay.Style.Height = Length.Percent( 100 );
		_overlay.Style.PointerEvents = PointerEvents.None;
		_overlay.Style.Display = DisplayMode.None;
		BuildOverlay();
	}

	private void BuildOverlay()
	{
		_overlay.DeleteChildren( true );
		// Project the entire instrument group from the fixed cockpit mount.
		_frame = Place( _overlay, 0, 0, 0, 0 );
		_frame.Style.Left = Length.Percent( 50 ); _frame.Style.Top = Length.Percent( 50 );
		// 160 x 166 reference layout, inset at the chamfered corners of the combiner.
		_heading = Caption( _frame, 0, -76, 80, 14, "" );
		Line( _frame, -46, -56, 92, 1 );
		Line( _frame, -1, -60, 2, 8 );
		_speed = Caption( _frame, -47, -47, 62, 16, "" );
		_height = Caption( _frame, 47, -47, 62, 16, "" );
		Caption( _frame, -47, -30, 60, 10, "KM/H" );
		Caption( _frame, 47, -30, 60, 10, "AGL M" );
		_sight = Place( _frame, 0, 0, 1, 1 );
		Line( _sight, -12, -1, 7, 2 ); Line( _sight, 5, -1, 7, 2 );
		Line( _sight, -1, -11, 2, 6 ); Line( _sight, -1, 5, 2, 6 );
		Line( _sight, -1, -1, 2, 2 );
		_offGlass = Place( _frame, 0, 0, 0, 0 );
		_offGlass.Style.Display = DisplayMode.None;
		Line( _offGlass, -7, -1, 13, 2 );
		Line( _offGlass, -1, -4, 9, 2 ).Style.Set( "transform", "rotate(40deg)" );
		Line( _offGlass, -1, 2, 9, 2 ).Style.Set( "transform", "rotate(-40deg)" );
		_gearLabel = Caption( _frame, -57, 34, 68, 11, "" );
		_burner = Caption( _frame, 0, 34, 40, 11, "" );
		_burner.Style.FontColor = new Color( 1f, .78f, .28f );
		_vertical = Caption( _frame, 57, 34, 67, 11, "" );
		_throttleLevel = Gauge( _frame, -68, 50, 136 );
		_readout = Place( _frame, 0, 57, 0, 0 );
		_weaponName = Caption( _readout, -15, 0, 113, 11, "" );
		_ammo = Caption( _readout, 54, -2, 37, 14, "" );
		_ammoFill = Gauge( _readout, -49, 16, 98 );
		_status = Caption( _readout, 0, 24, 138, 10, "" );
		_observedSelection = -1;
		_nextTelemetry = 0f;
	}

	private static Panel Place( Panel parent, float x, float y, float width, float height )
	{
		var panel = parent.AddChild<Panel>(); panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = x; panel.Style.Top = y; panel.Style.Width = width; panel.Style.Height = height;
		return panel;
	}

	private static Panel Line( Panel parent, float x, float y, float width, float height )
	{
		var line = Place( parent, x, y, width, height );
		line.Style.BackgroundColor = Green();
		line.Style.Set( "box-shadow", "0px 1px 1px #001a00" );
		return line;
	}

	private static Panel Gauge( Panel parent, float x, float y, float width )
	{
		var rail = Place( parent, x, y, width, 2 );
		rail.Style.BackgroundColor = new Color( 0f, .12f, 0f, .78f );
		return Line( rail, 0, 0, 0, 5 );
	}

	private static Label Caption( Panel parent, float centre, float y, float width, float size, string text )
	{
		var label = parent.AddChild<Label>(); label.Style.Position = PositionMode.Absolute;
		label.Style.Left = centre - width * .5f; label.Style.Top = y; label.Style.Width = width;
		label.Text = text;
		label.Style.FontFamily = "Roboto Mono"; label.Style.FontSize = size;
		label.Style.FontWeight = 600;
		label.Style.FontColor = Green();
		label.Style.Set( "text-stroke", "1px #001a00" );
		label.Style.Set( "text-shadow", "0px 1px 3px #001000" );
		label.Style.TextAlign = TextAlign.Center; label.Style.WhiteSpace = WhiteSpace.NoWrap;
		return label;
	}

	// Local to the fixed 160-unit combiner. Leave room for the entire symbol
	// and reserve the top and bottom instrument rows on every cockpit.
	private void PlacePrediction( float x, float y )
	{
		var dx = (x < 0f ? -x : x) / 65f;
		var dy = (y < 0f ? -y : y) / 62f;
		var extent = dx > dy ? dx : dy;
		if ( extent <= 1f )
		{
			_sight.Style.Left = x;
			_sight.Style.Top = y;
			_sight.Style.Display = DisplayMode.Flex;
			return;
		}
		// An off-glass impact has no valid crosshair here. A small directional
		// caret stays in the opening, including when a rocket leaves a side rail.
		var angle = Rotation.LookAt( new Vector3( x, y, 0 ) ).Angles().yaw;
		_offGlass.Style.Left = x / extent;
		// Keep the arrow between the altitude/speed and gear rows. Its angle
		// still follows the real projection, even for near-vertical offsets.
		_offGlass.Style.Top = MathX.Clamp( y / extent, -8f, 20f );
		_offGlass.Style.Set( "transform", "rotate(" + angle.ToString().Replace( ',', '.' ) + "deg)" );
		_offGlass.Style.Display = DisplayMode.Flex;
	}

	public void UpdateAircraft( AircraftController craft, bool cockpitCamera )
	{
		UpdateInView( craft, cockpitCamera, craft.Scene.Camera );
	}

	private void UpdateInView( AircraftController craft, bool cockpitCamera, CameraComponent camera )
	{
		if ( craft.Cockpit != _cockpit ) { _cockpit = craft.Cockpit; _fade = .24f; }
		var remaining = (float)_fade;
		_transition.Style.Display = remaining > 0f ? DisplayMode.Flex : DisplayMode.None;
		if ( remaining > 0f )
		{
			var t = MathX.Clamp( remaining < .12f ? remaining / .12f : (.24f - remaining) / .12f, 0f, 1f );
			_transition.Style.Opacity = t * t * (3f - 2f * t);
		}
		// A seated pilot can keep the old panel through a script reload.
		if ( _sight is null || _offGlass is null || _heading is null || _ammoFill is null || _readout is null || _burner is null ) BuildOverlay();
		_roster ??= AddChild<AircraftRoster>();
		_roster.Style.Display = craft.Kind == AircraftKind.Bomber ? DisplayMode.None : DisplayMode.Flex;
		if ( craft.Kind != AircraftKind.Bomber ) _roster.RefreshCrew( craft );
		var ability = craft.Abilities;
		var visible = craft.Kind != AircraftKind.Bomber && craft.Cockpit && cockpitCamera && AircraftPreferences.Current.CockpitHud && ability.IsValid() && camera.IsValid();
		_overlay.Style.Display = visible ? DisplayMode.Flex : DisplayMode.None;
		if ( !visible ) { _observedSelection = -1; _nextTelemetry = 0f; return; }
		var mount = craft.EyePosition;
		var offset = Vector3.Forward * (craft.Kind == AircraftKind.Ka50 ? 22f : craft.Kind == AircraftKind.Fighter3 ? 26f : craft.Kind == AircraftKind.Fighter2 ? 29f : 32f);
		bool remote = ability.AttackLoadout || ability.UtilityLoadout;
		var glass = mount.IsValid() ? mount.WorldPosition + mount.WorldRotation * offset : craft.WorldPosition + craft.WorldRotation.Forward * 1000f;
		if ( remote && mount.IsValid() ) glass = mount.WorldPosition + craft.WorldRotation * new Vector3( 30f, 0, -1.35f );
		var point = camera.PointToScreenNormal( glass, out var behind );
		if ( behind || point.x < -.25f || point.x > 1.25f || point.y < -.35f || point.y > 1.35f )
		{
			_overlay.Style.Display = DisplayMode.None;
			return;
		}
		_frame.Style.Left = Length.Percent( point.x * 100f );
		_frame.Style.Top = Length.Percent( point.y * 100f );
		// Reproject the physical aperture for FOV, eye motion and free look.
		float radius = remote ? 5.4f : craft.Kind switch
		{
			AircraftKind.Fighter1 => 3.05f,
			AircraftKind.Fighter2 => 2.58f,
			AircraftKind.Fighter3 => 2.45f,
			AircraftKind.Ka50 => 1.55f,
			_ => 4.2f
		};
		var left = camera.PointToScreenNormal( glass + craft.WorldRotation.Left * radius, out var off );
		var right = camera.PointToScreenNormal( glass + craft.WorldRotation.Right * radius, out var far );
		if ( off || far || Box.Rect.Width <= 0f || Box.Rect.Height <= 0f ) { _overlay.Style.Display = DisplayMode.None; return; }
		float width = (right.x - left.x) * Box.Rect.Width * ScaleFromScreen;
		// Respect the smaller projected dimension when the pilot looks sideways.
		var top = camera.PointToScreenNormal( glass + craft.WorldRotation.Up * radius, out var offTop );
		var bottom = camera.PointToScreenNormal( glass + craft.WorldRotation.Down * radius, out var offBottom );
		var height = (bottom.y - top.y) * Box.Rect.Height * ScaleFromScreen;
		if ( offTop || offBottom || width <= 0f || height <= 0f ) { _overlay.Style.Display = DisplayMode.None; return; }
		var scale = MathX.Clamp( (width < height ? width : height) / 160f, .05f, 3f );
		_frame.Style.Set( "transform", "scale(" + scale.ToString().Replace( ',', '.' ) + ")" );
		_sight.Style.Display = DisplayMode.None;
		_offGlass.Style.Display = DisplayMode.None;
		if ( !ability.Unarmed && ability.SelectedKind != AircraftAbilityKind.Recovery )
		{
			var aim = camera.PointToScreenNormal( ability.SightPoint(), out var behindGun );
			if ( !behindGun && float.IsFinite( aim.x ) && float.IsFinite( aim.y ) )
			{
				var x = (aim.x - point.x) * Box.Rect.Width * ScaleFromScreen / scale;
				var y = (aim.y - point.y) * Box.Rect.Height * ScaleFromScreen / scale;
				PlacePrediction( x, y );
			}
		}
		_heading.Text = $"{(360f - craft.WorldRotation.Angles().yaw) % 360f:000}";
		if ( (float)_nextTelemetry <= 0f )
		{
			_height.Text = craft.Altitude < 0f ? "---" : $"{craft.Altitude:0}";
			string gearFault = craft.Damage.IsValid() ? craft.Damage.GearFault() : "";
			string alert = craft.Damage.IsValid() ? craft.Damage.Alert() : "";
			var amber = new Color( 1f, .78f, .28f );
			_gearLabel.Text = gearFault.Length > 0 ? gearFault : craft.GearStatus;
			_gearLabel.Style.FontColor = gearFault.Length > 0 ? amber : Green();
			_burner.Text = craft.Afterburner > .01f ? "AB" : "";
			_throttleLevel.Style.BackgroundColor = craft.Afterburner > .01f ? new Color( 1f, .78f, .28f ) : Green();
			_speed.Text = $"{craft.Airspeed * .09144f:0}";
			_throttleLevel.Style.Width = Length.Percent( MathX.Clamp( craft.Throttle, 0f, 1f ) * 100f );
			_vertical.Style.FontColor = alert.Length > 0 ? amber : Green();
			_vertical.Text = alert.Length > 0 ? alert : craft.VerticalSpeed > .3f ? "V/S UP" : craft.VerticalSpeed < -.3f ? "V/S DN" : "V/S LVL";
			_nextTelemetry = .1f;
		}
		_readout.Style.Display = ability.Unarmed ? DisplayMode.None : DisplayMode.Flex;
		if ( ability.Unarmed ) return;
		_weaponName.Text = ability.SelectedName;
		// ReadyAt advances once per charge, including when selection changes in the same frame.
		if ( _observedSelection != ability.Selected ) _shotPulse = 0f;
		if ( _observedSelection >= 0 && ability.ReadyAt > _observedReadyAt && ability.LastChargedSlot == ability.Selected )
			_shotPulse = .13f;
		_observedSelection = ability.Selected;
		_observedReadyAt = ability.ReadyAt;
		_ammo.Text = $"{ability.Ammo}";
		var fraction = ability.SelectedCapacity > 0 ? MathX.Clamp( (float)ability.Ammo / ability.SelectedCapacity, 0f, 1f ) : 0f;
		_ammoFill.Style.Width = Length.Percent( fraction * 100f );
		var accent = fraction <= .15f ? new Color( 1f, .53f, .34f ) : Green();
		_ammo.Style.FontColor = (float)_shotPulse > 0f ? new Color( 1f, .80f, .38f ) : accent;
		var status = ability.WeaponStatus switch
		{
			AircraftWeaponStatus.Ready => "READY",
			AircraftWeaponStatus.Firing => ability.PendingRounds > 0 ? "FIRING" : "",
			AircraftWeaponStatus.Reloading or AircraftWeaponStatus.EngineOff => "",
			AircraftWeaponStatus.Empty => "EMPTY",
			AircraftWeaponStatus.Spooling => "SPOOLING",
			AircraftWeaponStatus.WeaponDamaged => "WEAPON DAMAGED",
			AircraftWeaponStatus.Blocked => "BLOCKED",
			AircraftWeaponStatus.Busy => "BUSY",
			_ => "WEAPON UNAVAILABLE"
		};
		if ( ability.OtherVolley && status.Length > 0 ) status = $"{ability.ActiveVolleyName}: {status}";
		_status.Text = status == "WEAPON UNAVAILABLE" ? "OFFLINE" : status;
		_status.Style.Display = status.Length > 0 ? DisplayMode.Flex : DisplayMode.None;
		_status.Style.FontColor = ability.WeaponStatus switch
		{
			AircraftWeaponStatus.Ready or AircraftWeaponStatus.Firing => Green(),
			AircraftWeaponStatus.Spooling => new Color( 1f, .77f, .38f ),
			_ => new Color( 1f, .48f, .34f )
		};
	}
}

public sealed class AircraftRoster : Panel
{
	private TimeUntil _refresh;
	private Label _header;
	private readonly System.Collections.Generic.List<Label> _rows = new();

	public AircraftRoster()
	{
		Style.Position = PositionMode.Absolute;
		Style.Bottom = 24; Style.Right = 22; Style.Width = 183;
		Style.PointerEvents = PointerEvents.None;
		Style.FlexDirection = FlexDirection.Column;
		Style.BackgroundColor = new Color( .026f, .065f, .09f, .24f );
		Style.Set( "padding", "6px 9px" );
		Style.Set( "border-radius", "4px" );
		_header = Row();
		_header.Style.FontColor = new Color( .45f, .95f, .84f );
		_header.Style.FontSize = 11;
	}
	private Label Row()
	{
		var label = AddChild<Label>();
		label.Style.FontFamily = "Roboto Mono"; label.Style.FontSize = 12;
		label.Style.FontColor = Color.White; label.Style.Height = 18;
		label.Style.Opacity = .82f;
		label.Style.Set( "text-shadow", "0 1px 2px #000000" );
		label.Style.WhiteSpace = WhiteSpace.NoWrap; label.Style.Overflow = OverflowMode.Hidden;
		return label;
	}
	private void Show( int i, string text )
	{
		if ( i == _rows.Count ) _rows.Add( Row() );
		_rows[i].Style.Display = DisplayMode.Flex;
		_rows[i].Text = text;
	}
	public void RefreshCrew( AircraftController craft )
	{
		if ( (float)_refresh > 0f ) return;
		_refresh = .25f;
		int total = 0, filled = 0;
		var pilot = craft.PilotController;
		Show( 0, "1  PILOT  " + (pilot.IsValid() ? pilot.Network.Owner?.DisplayName ?? "Pilot" : "Vacant") );
		foreach ( var seat in craft.GetComponentsInChildren<AircraftPassengerSeat>() )
		{
			total++;
			var rider = seat.Rider();
			if ( rider.IsValid() ) filled++;
			var name = rider.IsValid() ? rider.Network.Owner?.DisplayName ?? "Passenger" : "Vacant";
			var role = seat.GetComponent<SatelliteCrewGun>().IsValid() ? "MG" : "CREW";
			Show( total, $"{total+1}  {role}   {name}" );
			_rows[total].Style.FontColor = rider.IsValid() ? Color.White : new Color( .73f, .81f, .85f );
		}
		_header.Text = $"CREW   {filled + (pilot.IsValid() ? 1 : 0)} / {total + 1}";
		for ( int i = total + 1; i < _rows.Count; i++ ) _rows[i].Style.Display = DisplayMode.None;
	}
}

