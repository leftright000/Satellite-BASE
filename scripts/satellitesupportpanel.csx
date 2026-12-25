using Sandbox;
using Sandbox.UI;
using System;

public sealed class SatelliteSupportPanel : Panel
{
	private const float LocalHeight = SatelliteMapSystem.LocalHeight;
	private const int SupportOptionCount = 5;
	private const float DialInnerRadius = 0.205f;
	private const float DialOuterRadius = 0.462f;
	private const string Controls = "LMB  Mark  ·  Drag  Pan  ·  Wheel  Zoom  ·  RMB  Support  ·  Esc  Close";
	private readonly Panel _map;
	private readonly Panel _video;
	private readonly Panel _footprint;
	private readonly Panel _marker;
	private readonly Panel _signalDot;
	private readonly Panel _signalOverlay;
	private readonly Panel _wheelShade;
	private readonly Panel _wheel;
	private readonly Panel _wheelHub;
	private readonly Label _wheelTitle;
	private readonly Label _wheelHint;
	private readonly Label _link;
	private readonly Label _mode;
	private readonly Label _scale;
	private readonly Panel _zoomPointer;
	private readonly Panel _headingPointer;
	private readonly Label _status;
	private readonly Label _noSignal;
	private readonly Panel[] _options = new Panel[SupportOptionCount];
	private readonly Texture[] _dialTextures = new Texture[SupportOptionCount + 1];
	private readonly string[] _names = new string[] { "ARTILLERY", "ROCKETS", "HELICOPTER", "BOMBER", "CHEMICAL" };
	private readonly SatelliteAttackProfile[] _profiles = new SatelliteAttackProfile[SupportOptionCount];
	private Texture _feed;
	private int _wheelSector = -1;
	private int _wheelAudioSector = -1;
	private float _wheelAudioAt = -1f;
	private int _drawnSector = -2;
	private float _wheelSize;
	private Vector3 _worldMark;
	private Vector2 _projectedPoint;
	private float _captureTime;
	private bool _hasMark;
	private bool _pending;
	private bool _active;
	private int _call;
	private int _waitSeconds;
	private float _markerSeconds;
	private Vector2 _impactTimes;
	private RealTimeSince _sinceRequest;
	private RealTimeSince _lastCall;
	private TimeSince _attackAge;
	private RealTimeSince _wheelAge;
	private float _zoom = 1f;
	private float _maxZoom = 1f;
	private bool _centered;
	private SatelliteDroneStation _linkedStation;
	private int _linkedMap;
	private Vector3 _focus;
	private float _panX;
	private float _panY;
	private bool _gestureStarted;
	private bool _dragged;
	private bool _zoomedDuringPress;
	private Vector2 _pressPoint;
	private Vector2 _pressMouse;
	private Vector3 _pressMark;
	private float _pressTime;
	private bool _hasPressMark;
	private bool Previewing => _gestureStarted && !_dragged && _hasPressMark && !_active && !_pending;
	private float _ignoreClickFrame = -1f;
	private Vector2 _panAtPress;
	private bool _freeAnchor;
	private bool _dragSurface;
	private Vector3 _dragWorld;
	private Vector2 _dragUv;
	private string _notice;
	private bool _signalKnown;
	private bool _hasSignal;

	public Component Weapon { get; set; }

	public SatelliteSupportPanel()
	{
		for ( var index = 0; index < SupportOptionCount; index++ )
			_profiles[index] = SatelliteAttackProfile.For( (SatelliteCall)index );
		Style.Width = Length.Percent( 100 );
		Style.Height = Length.Percent( 100 );
		Style.BackgroundColor = new Color( 0.024f, 0.036f, 0.035f );
		Style.Overflow = OverflowMode.Hidden;

		_map = AddChild<Panel>();
		Fill( _map );
		_map.Style.Overflow = OverflowMode.Hidden;
		_map.Style.PointerEvents = PointerEvents.All;
		Action mark = () => { MarkPoint(); };
		Action show = () => { ShowMenu(); };
		Action<PanelEvent> drag = e => { StartDrag( e ); };
		Action<PanelEvent> move = e => { UpdateDrag(); };
		Action<PanelEvent> release = e => { EndDrag( e ); };
		_map.AddEventListener( "onclick", mark );
		_map.AddEventListener( "onrightclick", show );
		_map.AddEventListener( "onmousedown", drag );
		_map.AddEventListener( "onmousemove", move );
		_map.AddEventListener( "onmouseup", release );

		_video = _map.AddChild<Panel>();
		Fill( _video );
		_video.Style.BackgroundSizeX = Length.Percent( 100 );
		_video.Style.BackgroundSizeY = Length.Percent( 100 );

		var accent = new Color( 0.85f, 0.93f, 0.91f );
		var guides = _map.AddChild<Panel>();
		Fill( guides );
		var marks = new Color( 0.90f, 0.93f, 0.94f, 0.72f );
		Line( guides, 46, 49.9f, 2.4f, 0.25f, marks );
		Line( guides, 51.6f, 49.9f, 2.4f, 0.25f, marks );
		Line( guides, 49.9f, 43, 0.16f, 4.2f, marks );
		Line( guides, 49.9f, 52.8f, 0.16f, 4.2f, marks );
		for ( var tick = 0; tick < 9; tick++ )
		{
			Line( guides, 34 + tick * 4, 15, 0.13f, tick % 2 == 0 ? 1.7f : 0.9f, marks );
			Line( guides, 5, 28 + tick * 5, tick % 2 == 0 ? 1.5f : 0.8f, 0.25f, marks );
		}
		_zoomPointer = Line( guides, 4.65f, 58, 2.2f, 0.55f, accent );
		_headingPointer = Line( guides, 49.8f, 14.5f, 0.4f, 2.5f, accent );

		_footprint = _map.AddChild<Panel>();
		Fill( _footprint );
		_footprint.Style.Display = DisplayMode.None;
		for ( var corner = 0; corner < 4; corner++ )
		{
			var right = corner % 2 != 0;
			var bottom = corner >= 2;
			var horizontal = Line( _footprint, 0, 0, 17, 0, accent );
			var vertical = Line( _footprint, 0, 0, 0, 17, accent );
			horizontal.Style.Height = 1f;
			horizontal.Style.MaxWidth = 19;
			vertical.Style.Width = 1f;
			vertical.Style.MaxHeight = 19;
			if ( bottom )
			{
				horizontal.Style.Top = null;
				horizontal.Style.Bottom = 0;
				vertical.Style.Top = null;
				vertical.Style.Bottom = 0;
			}
			if ( right )
			{
				horizontal.Style.Left = null;
				horizontal.Style.Right = 0;
				vertical.Style.Left = null;
				vertical.Style.Right = 0;
			}
		}
		_marker = _map.AddChild<Panel>();
		_marker.Style.Position = PositionMode.Absolute;
		_marker.Style.PointerEvents = PointerEvents.None;
		_marker.Style.Display = DisplayMode.None;
		// Keep the target legible on both white-hot roofs and dark terrain.
		Line( _marker, 0, 40, 36, 20, Color.Black );
		Line( _marker, 64, 40, 36, 20, Color.Black );
		Line( _marker, 40, 0, 20, 36, Color.Black );
		Line( _marker, 40, 64, 20, 36, Color.Black );
		Line( _marker, 37, 37, 26, 26, Color.Black );
		Line( _marker, 5, 46, 26, 8, Color.White );
		Line( _marker, 69, 46, 26, 8, Color.White );
		Line( _marker, 46, 5, 8, 26, Color.White );
		Line( _marker, 46, 69, 8, 26, Color.White );
		Line( _marker, 44, 44, 12, 12, Color.White );

		var top = AddBar( _map, true );
		var linkGroup = top.AddChild<Panel>();
		linkGroup.Style.AlignItems = Align.Center;
		linkGroup.Style.FlexDirection = FlexDirection.Row;
		_signalDot = linkGroup.AddChild<Panel>();
		_signalDot.Style.Width = 3;
		_signalDot.Style.Height = 11;
		_signalDot.Style.MarginRight = 8;
		_signalDot.Style.BackgroundColor = accent;
		_link = LabelFor( linkGroup, "DRONE  /  OFFLINE", 12 );
		var tools = top.AddChild<Panel>();
		tools.Style.FlexDirection = FlexDirection.Row;
		Action toggle = () => { ToggleMode(); };
		Action zoomOut = () => { ZoomFromCenter( 0.8f ); };
		Action overview = () =>
		{
			_freeAnchor = false;
			if ( Weapon.IsValid() ) Weapon.Scene.Get<SatelliteMapSystem>()?.ReleasePoint();
			ZoomFromCenter( 1f / _zoom );
		};
		Action home = () => { _centered = false; CloseMenu(); };
		Action zoomIn = () => { ZoomFromCenter( 1.25f ); };
		Action close = () => { CloseMap(); };
		_mode = AddButton( tools, "IR / WHITE HOT", toggle, null );
		AddButton( tools, "LOCAL", home );
		AddButton( tools, "FULL MAP", overview );
		AddButton( tools, "−", zoomOut );
		AddButton( tools, "+", zoomIn );
		AddButton( tools, "✕", close );

		var footer = AddBar( _map, false );
		_status = LabelFor( footer, Controls, 11 );
		_scale = LabelFor( footer, "", 11 );

		_signalOverlay = _map.AddChild<Panel>();
		Fill( _signalOverlay );
		_signalOverlay.Style.AlignItems = Align.Center;
		_signalOverlay.Style.JustifyContent = Justify.Center;
		_signalOverlay.Style.BackgroundColor = new Color( 0.012f, 0.023f, 0.022f );
		_noSignal = LabelFor( _signalOverlay, "NO SIGNAL", 25 );
		_noSignal.Style.TextAlign = TextAlign.Center;
		// Keep the telemetry bars above the signal overlay.
		top.Style.ZIndex = 2;
		footer.Style.ZIndex = 2;

		_wheelShade = _map.AddChild<Panel>();
		Fill( _wheelShade );
		_wheelShade.Style.ZIndex = 3;
		_wheelShade.Style.PointerEvents = PointerEvents.All;
		_wheelShade.Style.BackgroundColor = new Color( 0f, 0f, 0f, 0.32f );
		_wheelShade.Style.AlignItems = Align.Center;
		_wheelShade.Style.JustifyContent = Justify.Center;
		Action<PanelEvent> dismiss = e => { e.StopPropagation(); CloseMenu( true ); };
		_wheelShade.AddEventListener( "onclick", dismiss );
		_wheelShade.AddEventListener( "onrightclick", dismiss );
		_wheelShade.Style.Display = DisplayMode.None;

		_wheel = _wheelShade.AddChild<Panel>();
		// Anchor the absolute sector labels to the centered dial.
		_wheel.Style.Position = PositionMode.Relative;
		_wheel.Style.PointerEvents = PointerEvents.All;
		_wheel.Style.BackgroundSizeX = Length.Percent( 100 );
		_wheel.Style.BackgroundSizeY = Length.Percent( 100 );
		Action<PanelEvent> select = e =>
		{
			e.StopPropagation();
			var choice = SectorAt( CursorFraction( _wheel ) );
			CloseMenu();
			if ( choice >= 0 ) CallSupport( choice );
		};
		_wheel.AddEventListener( "onclick", select );
		_wheelHub = _wheel.AddChild<Panel>();
		_wheelHub.Style.PointerEvents = PointerEvents.None;
		_wheelHub.Style.AlignItems = Align.Center;
		_wheelHub.Style.JustifyContent = Justify.Center;
		_wheelHub.Style.FlexDirection = FlexDirection.Column;
		_wheelTitle = LabelFor( _wheelHub, "SUPPORT", 11 );
		_wheelTitle.Style.FontColor = Color.White;
		_wheelTitle.Style.TextAlign = TextAlign.Center;
		_wheelHint = LabelFor( _wheelHub, "RMB  CANCEL", 8 );
		_wheelHint.Style.FontColor = new Color( 0.82f, 0.82f, 0.82f );
		_wheelHint.Style.MarginTop = 4;
		_wheelHint.Style.TextAlign = TextAlign.Center;
		AddSupportLabel( 0, "explosion" );
		AddSupportLabel( 1, "rocket_launch" );
		AddSupportLabel( 2, "helicopter" );
		AddSupportLabel( 3, "airplanemode_active" );
		AddSupportLabel( 4, "cloud" );
		LayoutWheel( 280 );
	}

	public override void Tick()
	{
		base.Tick();
		_noSignal.Style.Opacity = Pulse( 2.8f, 0.32f );
		_signalDot.Style.Opacity = _feed.IsValid() ? 0.92f : Pulse( 2.8f, 0.28f );
		if ( !Weapon.IsValid() ) return;
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		if ( map is null ) { _status.Text = "RELAY SYSTEM UNAVAILABLE"; return; }
		map.EnsureCapture();
		if ( _linkedStation != map.ActiveStation || _linkedMap != map.MapRevision )
		{
			_linkedMap = map.MapRevision;
			_linkedStation = map.ActiveStation;
			_centered = false;
			if ( _gestureStarted ) _map.SetMouseCapture( false );
			_gestureStarted = false;
			_ignoreClickFrame = -1f;
			map.ReleasePoint();
			_freeAnchor = false;
			if ( !_pending && !_active ) _hasMark = false;
			CloseMenu();
		}
		UpdateSignal( map );
		if ( map.HasMap && map.ActiveStation.IsValid() && !_centered ) CenterOnPlayer( map );
		if ( map.Tracking )
		{
			_focus = map.FrameFocus;
			_panX = map.FramePan.x;
			_panY = map.FramePan.y;
		}
		else if ( _centered && !map.Launching && _zoom > 1f )
			SetPan( new Vector2( .5f, .5f ) - map.OverviewPoint( _focus ) * _zoom );
		map.SetViewport( _zoom, _focus );
		if ( _wheelShade.Style.Display == DisplayMode.Flex ) UpdateWheel();
		UpdateMark( map );
		UpdateStatus( map );
	}

	private void UpdateSignal( SatelliteMapSystem map )
	{
		var frame = map.IsReady ? map.Snapshot : null;
		UpdateLinkAudio( frame is not null );
		if ( frame != _feed )
		{
			_feed = frame;
			_video.Style.SetBackgroundImage( frame );
		}

		_mode.Text = map.Thermal ? "IR / WHITE HOT" : "EO / COLOR";
		_link.Text = frame is null ? "LINK LOST" : map.Launching ? (map.FrameTime - map.ActiveStation.LaunchedAt < SatelliteDroneStation.SpoolTime ? "MOTOR  /  START" : "DRONE  /  CLIMBING") : "DRONE  /  LIVE";
		_scale.Text = frame is null || map.Launching ? "" : $"FOV  {map.ViewSize / map.FrameZoom * SatelliteMapSystem.FeedAspect * 0.0254f:0} m";
		_zoomPointer.Style.Top = Length.Percent( 68f - 40f * (1f - 1f / map.FrameZoom) );
		_headingPointer.Style.Left = Length.Percent( 50f + 16f * map.OrbitHeading( map.FrameTime ).Forward.y );
		_signalOverlay.Style.Display = frame is null ? DisplayMode.Flex : DisplayMode.None;
		if ( frame is null )
		{
			if ( !map.ActiveStation.IsValid() ) _centered = false;
			if ( _gestureStarted ) _map.SetMouseCapture( false );
			_gestureStarted = false;
			_ignoreClickFrame = -1f;
			map.ReleasePoint();
			_freeAnchor = false;
			if ( !_pending && !_active ) _hasMark = false;
			CloseMenu();
		}
	}

	private void UpdateLinkAudio( bool linked )
	{
		if ( _signalKnown && linked != _hasSignal ) PlayUi( linked ? "ui_confirm" : "radio_static" );
		_signalKnown = true;
		_hasSignal = linked;
	}

	private void UpdateStatus( SatelliteMapSystem map )
	{
		if ( _feed is null )
		{
			_status.Text = !map.HasMap && map.HasStation ? "WAITING FOR MAP" : map.ActiveStation.IsValid() ? "CONNECTING TO DRONE" : map.HasStation ? "LINK OFFLINE  ·  Use relay to launch" : "NO RELAY  ·  Q / Satellite BASE / Gear";
			return;
		}
		if ( map.Launching )
		{
			_status.Text = "MARK INHIBITED  ·  Acquiring survey altitude";
			return;
		}
		if ( _pending && _sinceRequest > 5f )
		{
			_pending = false;
			_notice = "No server response. Select support again.";
			PlayUi( "ui_error" );
		}
		if ( _active )
		{
			var profile = _profiles[_call];
			var untilImpact = _impactTimes.x - (float)_attackAge;
			var untilEnd = MathX.CeilToInt( _markerSeconds - (float)_attackAge );
			var untilEntry = profile.EntryDelay - (float)_attackAge;
			if ( profile.EntryDelay > 0f && untilEntry > 0f ) _status.Text = $"{_names[_call]} DISPATCHED  ·  {MathX.CeilToInt( untilEntry )}s";
			else if ( untilImpact > 0f ) _status.Text = $"{_names[_call]} INBOUND  ·  {MathX.CeilToInt( untilImpact )}s";
			else
			{
				var lastImpact = _impactTimes.y;
				var phase = profile.Linger > 0f ? "DISPERSING" :
					profile.PassTime > 0f && _attackAge >= lastImpact ? "DEPARTING" : "ACTIVE";
				_status.Text = $"{_names[_call]} {phase}  ·  {untilEnd}s";
			}
			return;
		}
		if ( _waitSeconds > 0 )
		{
			var remaining = _waitSeconds - (float)_lastCall;
			if ( remaining > 0f )
			{
				_status.Text = $"Support available in {MathX.CeilToInt( remaining )}s";
				return;
			}
			_waitSeconds = 0;
		}
		_status.Text = _pending ? "Request sent…" : _notice ?? Controls;
	}

	private void CenterOnPlayer( SatelliteMapSystem map )
	{
		var player = Weapon.GetComponentInParent<Player>( true );
		if ( !player.IsValid() ) return;
		_freeAnchor = false;
		map.ReleasePoint();
		_maxZoom = map.ViewSize > 300f ? map.ViewSize / 300f : 1f;
		_zoom = map.ViewSize > LocalHeight ? map.ViewSize / LocalHeight : 1f;
		_focus = player.WorldPosition + Vector3.Up * 36f;
		if ( Weapon is SatelliteSupportWeapon handset ) handset.Survey( _focus, _zoom );
		_centered = true;
	}

	private static float Pulse( float period, float minimum )
	{
		var wave = (Rotation.FromYaw( (Time.Now % period) * 360f / period ) * Vector3.Forward).x;
		return minimum + (1f - minimum) * (0.5f + wave * 0.5f);
	}

	private void StartDrag( PanelEvent e )
	{
		if ( e is not MousePanelEvent mouse || mouse.MouseButton != MouseButtons.Left || e.Target != _map ) return;
		if ( !_feed.IsValid() || !Weapon.IsValid() || _wheelShade.Style.Display == DisplayMode.Flex ) return;
		_map.SetMouseCapture( true );
		_gestureStarted = true;
		_ignoreClickFrame = -1f;
		_dragged = false;
		_zoomedDuringPress = false;
		_pressPoint = CursorFraction( _map );
		_pressMouse = Mouse.Position;
		_panAtPress = new Vector2( _panX, _panY );
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		_hasPressMark = map is not null && map.TryCaptureMark( _pressPoint, out _pressMark );
		_dragSurface = _hasPressMark;
		_pressTime = map is not null ? map.ExposureTime : 0f;
		// Lock the rendered surface on mouse-down. A click may arrive many orbit frames later.
		if ( Previewing ) map.TrackPoint( _pressMark, _pressPoint );
	}

	private void UpdateDrag()
	{
		if ( !_gestureStarted || _zoomedDuringPress || _wheelShade.Style.Display == DisplayMode.Flex ) return;
		var cursor = CursorFraction( _map );
		// WorldPanel coordinates also move when the laptop moves under a stationary mouse.
		if ( !_dragged && ((Mouse.Position - _pressMouse).LengthSquared < 144f || (cursor - _pressPoint).LengthSquared < .00015f) ) return;
		if ( !_dragged && _zoom <= 1f ) return;
		if ( !_dragged && Weapon.IsValid() )
		{
			var map = Weapon.Scene.Get<SatelliteMapSystem>();
			if ( map is not null )
			{
				_panAtPress = map.FramePan;
				map.ReleasePoint();
			}
		}
		_dragged = true;
		if ( _dragSurface && Weapon.IsValid() )
		{
			var feed = Weapon.Scene.Get<SatelliteMapSystem>();
			if ( feed is null ) return;
			_freeAnchor = true;
			_dragWorld = _pressMark;
			_dragUv = new Vector2( MathX.Clamp( cursor.x, 0f, 1f ), MathX.Clamp( cursor.y, 0f, 1f ) );
			feed.TrackPoint( _dragWorld, _dragUv );
			return;
		}
		SetPan( _panAtPress + cursor - _pressPoint );
		SaveFocus();
	}

	private void EndDrag( PanelEvent e )
	{
		if ( e is MousePanelEvent mouse && mouse.MouseButton == MouseButtons.Left )
		{
			// WorldPanel can suppress onclick after a long hold. Commit once on release.
			if ( !_gestureStarted ) return;
			_map.SetMouseCapture( false );
			MarkPoint();
			_ignoreClickFrame = Time.Now;
		}
	}

	internal void HandleMouseWheel( Vector2 value )
	{
		if ( !_feed.IsValid() || value.y == 0f || _wheelShade.Style.Display == DisplayMode.Flex ) return;
		if ( _gestureStarted && !Previewing ) _zoomedDuringPress = true;
		var anchor = _map.HasHovered ? CursorFraction( _map ) : new Vector2( 0.5f, 0.5f );
		if ( anchor.x < 0f || anchor.y < 0f || anchor.x > 1f || anchor.y > 1f )
			anchor = new Vector2( 0.5f, 0.5f );
		var amount = value.y < 0f ? -value.y : value.y;
		var steps = MathX.Clamp( MathX.CeilToInt( amount ), 1, 4 );
		var step = value.y < 0f ? 1.25f : 0.8f;
		var factor = 1f;
		for ( var i = 0; i < steps; i++ ) factor *= step;
		ZoomAt( factor, anchor.x, anchor.y );
		PlayUi( "ui_click" );
	}

	private void ZoomAt( float factor, float x, float y )
	{
		var anchor = new Vector2( x, y );
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		var original = map is not null && map.IsReady ? (anchor - map.FramePan) / map.FrameZoom : (anchor - new Vector2( _panX, _panY )) / _zoom;
		_zoom = MathX.Clamp( _zoom * factor, 1f, _maxZoom );
		if ( map is not null && _zoom <= 1f && _freeAnchor && !Previewing )
		{
			map.ReleasePoint();
			_freeAnchor = false;
		}
		if ( map is not null && _zoom > 1f && !_hasMark && !Previewing && !_dragged &&
			map.TryCaptureMark( anchor, out var surface ) )
		{
			_freeAnchor = true;
			_dragWorld = surface;
			map.TrackPoint( surface, anchor );
		}
		if ( map is not null && map.Tracking )
		{
			if ( Weapon is SatelliteSupportWeapon handset ) handset.Survey( Previewing ? _pressMark : _freeAnchor ? _dragWorld : _worldMark, _zoom );
			return;
		}
		SetPan( anchor - original * _zoom );
		SaveFocus();
		CloseMenu();
	}

	private void SetPan( Vector2 position )
	{
		_panX = MathX.Clamp( position.x, 1f - _zoom, 0f );
		_panY = MathX.Clamp( position.y, 1f - _zoom, 0f );
	}

	private void SaveFocus()
	{
		if ( !_centered || !Weapon.IsValid() ) return;
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		if ( map is null || map.Launching ) return;
		var center = (new Vector2( 0.5f, 0.5f ) - new Vector2( _panX, _panY )) / _zoom;
		_focus = map.ClampFocus( map.FocusOnPlane( center, _focus.z ) );
		if ( Weapon is SatelliteSupportWeapon handset ) handset.Survey( _focus, _zoom );
	}

	private void ZoomFromCenter( float factor ) => ZoomAt( factor, 0.5f, 0.5f );

	private static Vector2 CursorFraction( Panel panel )
	{
		var box = panel.Box.Rect;
		if ( box.Width <= 0f || box.Height <= 0f ) return new Vector2( -1f, -1f );
		var cursor = panel.MousePosition;
		return new Vector2( cursor.x / box.Width, cursor.y / box.Height );
	}

	private void MarkPoint()
	{
		var suppress = _dragged || _zoomedDuringPress || _wheelShade.Style.Display == DisplayMode.Flex;
		if ( !_gestureStarted && Time.Now - _ignoreClickFrame < .12f ) return;
		var usePress = _gestureStarted;
		_ignoreClickFrame = -1f;
		_gestureStarted = false;
		_dragged = false;
		_zoomedDuringPress = false;
		if ( suppress || !_feed.IsValid() || !Weapon.IsValid() || _pending || _active ) return;
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		if ( map is null || !map.IsReady || map.Launching ) return;
		if ( usePress )
		{
			_hasMark = _hasPressMark;
			_worldMark = _pressMark;
			_captureTime = _pressTime;
		}
		else
		{
			_hasMark = map.TryCaptureMark( CursorFraction( _map ), out _worldMark );
			_captureTime = map.ExposureTime;
		}
		_freeAnchor = false;
		if ( _hasMark )
		{
			map.TrackPoint( _worldMark, usePress ? _pressPoint : CursorFraction( _map ) );
			if ( Weapon is SatelliteSupportWeapon handset ) handset.Survey( _worldMark, _zoom );
		}
		else map.ReleasePoint();
		_notice = _hasMark ? "Mark set. RMB opens support." : "No surface at this point.";
		PlayUi( _hasMark ? "ui_click" : "ui_error" );
		_call = 0;
		CloseMenu();
	}

	private void KeepView( SatelliteMapSystem map )
	{
		if ( _freeAnchor || !map.Tracking || !map.IsReady ) return;
		_freeAnchor = true;
		_dragWorld = _worldMark;
	}

	private void UpdateMark( SatelliteMapSystem map )
	{
		if ( _active && _attackAge >= _markerSeconds )
		{
			_active = false;
			_hasMark = false;
			_notice = null;
			KeepView( map );
		}
		if ( _hasMark && !_active && !_pending && Time.Now - _captureTime > 60f )
		{
			_hasMark = false;
			KeepView( map );
			_notice = "Mark expired. Place a new mark.";
			CloseMenu();
		}
		if ( !_hasMark && !Previewing && !_freeAnchor ) map.ReleasePoint();
		if ( (!Previewing && !_hasMark) || !map.IsReady || map.Launching || map.ViewSize <= 0f )
		{
			_marker.Style.Display = DisplayMode.None;
			_footprint.Style.Display = DisplayMode.None;
			return;
		}
		var point = map.ProjectMark( Previewing ? _pressMark : _worldMark );
		var x = point.x;
		var y = point.y;
		_projectedPoint = point;
		var preview = _wheelSector >= 0 ? _wheelSector : _call;
		var radius = map.ProjectGroundRadius( _profiles[preview].AreaRadius ) * map.FrameZoom;
		var scale = _map.ScaleFromScreen;
		var width = _map.Box.Rect.Width * scale;
		var height = _map.Box.Rect.Height * scale;
		if ( width <= 0f || height <= 0f ) return;
		if ( x >= 0f && x <= 1f && y >= 0f && y <= 1f )
		{
			Place( _marker, x * width, y * height, 28f, 28f );
			_marker.Style.Opacity = _pending ? Pulse( 0.8f, 0.5f ) : 1f;
			_marker.Style.Display = DisplayMode.Flex;
		}
		else _marker.Style.Display = DisplayMode.None;
		Place( _footprint, x * width, y * height, radius.x * width * 2f, radius.y * height * 2f );
		_footprint.Style.Opacity = _active ? Pulse( 1.6f, 0.55f ) : 0.58f;
		_footprint.Style.Display = DisplayMode.Flex;
	}

	private void ShowMenu()
	{
		if ( _gestureStarted || !_hasMark || _pending || _active || _waitSeconds > 0 || !_feed.IsValid() ) return;
		if ( _wheelShade.Style.Display != DisplayMode.Flex ) PlayUi( "ui_click" );
		_wheelShade.Style.Display = DisplayMode.Flex;
		_wheelAge = 0;
		_wheelAudioSector = -1;
		_wheelAudioAt = -1f;
		SetWheelSector( -1 );
	}

	private void UpdateWheel()
	{
		var height = _map.Box.Rect.Height * _map.ScaleFromScreen;
		if ( height > 0f ) LayoutWheel( MathX.Clamp( height * 0.85f, 180f, 370f ) );
		_wheel.Style.Opacity = 0.4f + 0.6f * MathX.Clamp( (float)_wheelAge * 9f, 0f, 1f );
		var sector = _wheel.HasHovered ? SectorAt( CursorFraction( _wheel ) ) : -1;
		SetWheelSector( sector );
		if ( sector == _drawnSector ) return;
		var slot = sector + 1;
		var texture = _dialTextures[slot];
		if ( !texture.IsValid() )
		{
			texture = Texture.Load( $"ui/recon/support_dial_{slot}.png" );
			_dialTextures[slot] = texture;
		}
		_wheel.Style.SetBackgroundImage( texture );
		_drawnSector = sector;
	}

	private void SetWheelSector( int sector )
	{
		if ( sector == _wheelSector ) return;
		if ( _wheelSector >= 0 ) _options[_wheelSector].Style.Opacity = 0.8f;
		_wheelSector = sector;
		if ( sector >= 0 )
		{
			if ( _wheelShade.Style.Display == DisplayMode.Flex )
			{
				if ( _wheelAudioSector >= 0 && sector != _wheelAudioSector && Time.Now - _wheelAudioAt >= .08f )
				{
					PlayUi( "ui_click", .24f );
					_wheelAudioAt = Time.Now;
				}
				_wheelAudioSector = sector;
			}
			_options[sector].Style.Opacity = 1f;
		}
		_wheelTitle.Text = sector >= 0 ? _names[sector] : "SUPPORT";
		_wheelHint.Text = sector >= 0 ? "LMB  CONFIRM" : "RMB  CANCEL";
	}

	private void CloseMenu( bool audible = false )
	{
		if ( audible && _wheelShade.Style.Display == DisplayMode.Flex ) PlayUi( "ui_click" );
		_wheelShade.Style.Display = DisplayMode.None;
		SetWheelSector( -1 );
	}

	internal static Vector2 OptionCenter( int index )
		=> new Vector2( 0.5f, 0.5f ) + SectorAxis( index ) * 0.334f;

	private static Vector2 SectorAxis( int index )
	{
		var axis = Rotation.FromYaw( -90f + index * 72f ) * Vector3.Forward;
		return new Vector2( axis.x, axis.y );
	}

	internal static int SectorAt( Vector2 cursor )
	{
		var offset = cursor - new Vector2( 0.5f, 0.5f );
		var radius = offset.Length;
		if ( radius < DialInnerRadius || radius > DialOuterRadius ) return -1;

		// Cosine of the painted sector's half-angle, 31.5 degrees.
		var minimumAlignment = radius * 0.85264f;
		for ( var index = 0; index < SupportOptionCount; index++ )
		{
			var axis = SectorAxis( index );
			if ( offset.x * axis.x + offset.y * axis.y >= minimumAlignment ) return index;
		}
		return -1;
	}

	private void LayoutWheel( float size )
	{
		if ( size == _wheelSize ) return;
		_wheelSize = size;
		_wheel.Style.Width = size;
		_wheel.Style.Height = size;
		_wheelTitle.Style.FontSize = MathX.Clamp( size * 0.037f, 8f, 13f );
		Place( _wheelHub, size * 0.5f, size * 0.5f, size * 0.38f, size * 0.38f );
		for ( var index = 0; index < SupportOptionCount; index++ )
		{
			var center = OptionCenter( index ) * size;
			Place( _options[index], center.x, center.y, size * 0.33f, size * 0.19f );
		}
	}

	private void CallSupport( int call )
	{
		if ( Weapon is not SatelliteSupportWeapon weapon || !weapon.IsValid() || !_hasMark || _pending || _waitSeconds > 0 ) return;
		_call = call;
		_pending = true;
		_sinceRequest = 0;
		PlayUi( "ui_click" );
		weapon.RequestSupport( call, _worldMark, _captureTime );
	}

	internal void ShowResult( int result, Vector2 impacts, float startedAt )
	{
		if ( _pending ) PlayUi( result == SatelliteStrikeSystem.Accepted ? "ui_confirm" : "ui_error" );
		_pending = false;
		if ( result == SatelliteStrikeSystem.InvalidTarget )
		{
			_notice = "Target unavailable. Place a new mark.";
			_hasMark = false;
			return;
		}
		_lastCall = 0;
		_waitSeconds = result == SatelliteStrikeSystem.Accepted ? SatelliteStrikeSystem.Cooldown : result;
		if ( result != SatelliteStrikeSystem.Accepted ) return;
		_active = true;
		_attackAge = Time.Now > startedAt ? Time.Now - startedAt : 0f;
		_impactTimes = impacts;
		var end = impacts.y + _profiles[_call].Linger;
		var flyoverEnd = _profiles[_call].FlyoverEnd;
		_markerSeconds = flyoverEnd > end ? flyoverEnd : end;
	}

	private void ToggleMode()
	{
		if ( !Weapon.IsValid() ) return;
		var map = Weapon.Scene.Get<SatelliteMapSystem>();
		if ( map is not null )
		{
			map.SetThermal( !map.Thermal );
			PlayUi( "ui_mode" );
		}
	}

	private static void PlayUi( string key, float volume = 1f )
	{
		try { SatelliteSpatialAudio.PlayLocal( key, volume ); }
		catch ( Exception exception ) { Log.Warning( $"Satellite support UI audio {key} could not play: {exception.Message}" ); }
	}

	private void CloseMap()
	{
		if ( Weapon is SatelliteSupportWeapon weapon ) weapon.CloseMap();
	}

	private void AddSupportLabel( int sector, string icon )
	{
		var option = _wheel.AddChild<Panel>();
		_options[sector] = option;
		option.Style.PointerEvents = PointerEvents.None;
		option.Style.AlignItems = Align.Center;
		option.Style.JustifyContent = Justify.Center;
		option.Style.FlexDirection = FlexDirection.Column;
		option.Style.Opacity = 0.8f;
		var glyph = option.AddChild<IconPanel>();
		glyph.Text = icon;
		glyph.Style.FontSize = 17;
		glyph.Style.FontColor = Color.White;
		glyph.Style.PointerEvents = PointerEvents.None;
		var label = LabelFor( option, _names[sector], 9 );
		label.Style.FontColor = Color.White;
		label.Style.TextAlign = TextAlign.Center;
	}

	private static void Place( Panel panel, float x, float y, float width, float height )
	{
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = x - width * 0.5f;
		panel.Style.Top = y - height * 0.5f;
		panel.Style.Width = width;
		panel.Style.Height = height;
	}

	private static void Fill( Panel panel )
	{
		panel.Style.Position = PositionMode.Absolute;
		panel.Style.Left = 0;
		panel.Style.Top = 0;
		panel.Style.Width = Length.Percent( 100 );
		panel.Style.Height = Length.Percent( 100 );
		panel.Style.PointerEvents = PointerEvents.None;
	}

	private static void Round( Panel panel )
	{
		panel.Style.BorderTopLeftRadius = Length.Percent( 50 );
		panel.Style.BorderTopRightRadius = Length.Percent( 50 );
		panel.Style.BorderBottomLeftRadius = Length.Percent( 50 );
		panel.Style.BorderBottomRightRadius = Length.Percent( 50 );
	}

	private static Panel AddBar( Panel parent, bool top )
	{
		var bar = parent.AddChild<Panel>();
		bar.Style.Position = PositionMode.Absolute;
		bar.Style.Left = 0;
		if ( top ) bar.Style.Top = 0;
		else bar.Style.Bottom = 0;
		bar.Style.Width = Length.Percent( 100 );
		bar.Style.Height = top ? 34 : 24;
		bar.Style.PaddingLeft = 10;
		bar.Style.PaddingRight = 8;
		bar.Style.BackgroundColor = new Color( 0.028f, 0.034f, 0.038f, 0.95f );
		bar.Style.FontFamily = "Roboto Mono";
		bar.Style.BorderColor = new Color( 0.45f, 0.50f, 0.52f, 0.50f );
		if ( top ) bar.Style.BorderBottomWidth = 1;
		else bar.Style.BorderTopWidth = 1;
		bar.Style.FlexDirection = FlexDirection.Row;
		bar.Style.AlignItems = Align.Center;
		bar.Style.JustifyContent = Justify.SpaceBetween;
		bar.Style.PointerEvents = top ? PointerEvents.All : PointerEvents.None;
		return bar;
	}

	private static Label LabelFor( Panel parent, string text, float size )
	{
		var label = parent.AddChild<Label>();
		label.Text = text;
		label.Style.FontSize = size;
		label.Style.FontColor = new Color( 0.86f, 0.93f, 0.88f );
		label.Style.PointerEvents = PointerEvents.None;
		return label;
	}

	private static Label AddButton( Panel parent, string text, Action onClick, string sound = "ui_click" )
	{
		var button = LabelFor( parent, text, 11 );
		button.Style.PointerEvents = PointerEvents.All;
		button.Style.Padding = 6;
		button.Style.MinWidth = 26;
		button.Style.Height = 26;
		button.Style.MarginLeft = 3;
		button.Style.BackgroundColor = new Color( 0.10f, 0.13f, 0.12f );
		button.Style.BorderBottomWidth = 2;
		button.Style.BorderColor = new Color( 0.40f, 0.48f, 0.44f, 0.85f );
		button.Style.TextAlign = TextAlign.Center;
		button.Style.JustifyContent = Justify.Center;
		Action<PanelEvent> click = e => { e.StopPropagation(); if ( sound is not null ) PlayUi( sound ); onClick(); };
		button.AddEventListener( "onclick", click );
		return button;
	}

	private static Panel Line( Panel parent, float x, float y, float width, float height, Color color )
	{
		var line = parent.AddChild<Panel>();
		line.Style.Position = PositionMode.Absolute;
		line.Style.Left = Length.Percent( x );
		line.Style.Top = Length.Percent( y );
		line.Style.Width = Length.Percent( width );
		line.Style.Height = Length.Percent( height );
		line.Style.BackgroundColor = color;
		line.Style.PointerEvents = PointerEvents.None;
		return line;
	}
}
