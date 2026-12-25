using Sandbox;
using Sandbox.Npcs;
using Sandbox.Rendering;
using System;

public sealed class SatelliteMapSystem : GameObjectSystem
{
	private StSceneCache _cache;
	internal StSceneCache Cache => _cache ??= new StSceneCache( Scene );
	private float _idleStationProbe;
	private const int ImageWidth = 960;
	private const int ImageHeight = 540;
	public const float FeedAspect = 16f / 9f;
	// Aircraft_Test places a separate runway above the playable map. Exclude it from both the image and picking.
	private const string TestStageTag = "aircraft_test_stage";
	private float _shockUntil;
	private CameraComponent _camera;
	private CommandList _commands;
	private Material _sensor;
	private Material _whiteHot;
	private bool _thermal = true;
	private float _requestedZoom = 1f;
	private Vector3 _requestedFocus;
	private Vector3 _frameFocus;
	private SatelliteDroneStation _flightStation;
	private const float OrbitDegreesPerSecond = 10f;
	private const float RadiusToHeight = 0.7812856f; // Ground radius for a 52-degree look-down angle.
	internal float FrameZoom { get; private set; } = 1f;
	internal Vector2 FramePan { get; private set; }
	private MapInstance _map;
	private string _mapName;
	private BBox _sourceBounds;
	private float _settleProbeAt;
	private bool _settleProbePending;
	internal int MapRevision { get; private set; }
	private int _framesRemaining;
	private Vector3 _viewPosition;
	private Vector3 _mapCenter;
	private BBox _mapBounds;
	private bool _skyCap;
	private bool _solidClip;
	private bool _freshLens;
	private float _lastRenderAt;
	private bool _manualFeed;
	private bool _videoReady;
	private Vector3 _anchor;
	private Vector2 _anchorUV;
	internal bool Tracking { get; private set; }
	internal Vector3 FrameFocus => _frameFocus;

	internal void TrackPoint( Vector3 world, Vector2 uv )
	{
		_anchor = world;
		_anchorUV = uv;
		Tracking = true;
	}

	internal void ReleasePoint() => Tracking = false;
	private float _viewSize;
	private float _traceDistance;
	private bool _feedActive;

	public Texture Snapshot { get; private set; }
	public bool IsReady => _feedActive && _camera.IsValid() && _videoReady && _framesRemaining == 0 && Snapshot.IsValid();
	public float ViewSize => _viewSize;
	public bool HasMap => _traceDistance > 0f && (_map is null || _map.IsValid());
	private float _nextMapProbe;
	public float FrameTime { get; private set; }
	public bool Thermal => _thermal;
	private const string SmokeSettingsFile = "satellite_fire_support_smoke.txt";
	private bool _loadedSmokeSetting;
	internal float SmokeSeconds { get; private set; }
	internal float SavedSmokeDuration()
	{
		if ( Networking.IsHost && !_loadedSmokeSetting )
		{
			_loadedSmokeSetting = true;
			if ( FileSystem.Data.FileExists( SmokeSettingsFile ) )
				SmokeSeconds = SatelliteSettingsPage.ClampSeconds( FileSystem.Data.ReadAllText( SmokeSettingsFile ).ToFloat( 45f ) );
		}
		return SmokeSeconds;
	}
	internal void SetSmokeDuration( float seconds )
	{
		if ( !Networking.IsHost ) return;
		_loadedSmokeSetting = true;
		SmokeSeconds = seconds;
		FileSystem.Data.WriteAllText( SmokeSettingsFile, $"{MathX.CeilToInt( seconds )}" );
		foreach ( var relay in Scene.GetAllComponents<SatelliteDroneStation>() ) relay.BombSmokeSeconds = seconds;
	}
	public SatelliteDroneStation ActiveStation { get; private set; }
	public bool Launching => ActiveStation.IsValid() && FrameTime < ActiveStation.LaunchedAt + SatelliteDroneStation.LaunchDuration;
	public bool HasStation
	{
		get
		{
			foreach ( var station in Scene.GetAllComponents<SatelliteDroneStation>() )
				if ( station.IsValid() && station.Enabled ) return true;
			return false;
		}
	}

	public SatelliteMapSystem( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.StartUpdate, 0, UpdateCapture, "Recon video" );
	}

	// Breen can drop a stage listener during a live script reload.
	internal void EnsureCapture()
	{
		// A relay can spawn during the no-geometry retry window. Its position
		// is enough for the local fallback, even in the current frame.
		if ( !HasMap && HasStation ) _nextMapProbe = 0f;
		if ( !HasMap || FrameTime != Time.Now ) UpdateCapture();
	}

	private void UpdateCapture()
	{
		if ( !Game.IsPlaying || (FrameTime == Time.Now && HasMap) ) return;
		Cache.Frame();
		if ( Snapshot.IsValid() && Snapshot.Width != ImageWidth ) ResetCapture();
		if ( _map is not null && (!_map.IsValid() || !_map.IsLoaded || _map.MapName != _mapName || _traceDistance <= 0f) )
			ResetCapture();

		// IsLoaded can precede the new collision tree, with the previous level's bounds
		// still present on the same MapInstance. Re-sample once, then only on a bounds change.
		if ( _map.IsValid() && Time.Now >= _nextMapProbe )
		{
			_nextMapProbe = Time.Now + .5f;
			var current = _map.Bounds;
			if ( (_settleProbePending && Time.Now >= _settleProbeAt) ||
				current.Mins != _sourceBounds.Mins || current.Maxs != _sourceBounds.Maxs )
			{
				_settleProbePending = false;
				if ( TryFrameMap( _map ) && _camera.IsValid() ) _camera.ZFar = _traceDistance;
			}
		}

		if ( _map is null && Time.Now >= _nextMapProbe )
		{
			_nextMapProbe = Time.Now + 2f;
			MapInstance map = null;
			foreach ( var candidate in Scene.GetAllComponents<MapInstance>() )
			{
				if ( !candidate.IsLoaded ) continue;
				if ( !map.IsValid() || candidate.UseMapFromLaunch ) map = candidate;
				if ( candidate.UseMapFromLaunch ) break;
			}
			if ( map.IsValid() && TryFrameMap( map ) )
			{
				_map = map;
				_mapName = map.MapName;
				_settleProbePending = true;
				_settleProbeAt = Time.Now + 1.5f;
				_nextMapProbe = Time.Now + .5f;
				if ( _camera.IsValid() ) _camera.ZFar = _traceDistance;
			}
			else if ( !HasMap && !TryFrameMap( null ) ) { _nextMapProbe = Time.Now + .4f; return; }
		}

		if ( !HasMap ) return;
		FrameTime = Time.Now;
		// Avoid scanning for relays every idle frame. Opening the feed or launching
		// a station forces a fresh lookup immediately.
		if ( _feedActive || ActiveStation.IsValid() || Time.Now >= _idleStationProbe )
		{
			FindActiveStation();
			_idleStationProbe = Time.Now + .20f;
		}
		if ( ActiveStation != _flightStation )
		{
			ReleasePoint();
			_framesRemaining = 2;
			OpenLocalView();
		}
		_flightStation = ActiveStation;
		var shouldRender = _feedActive && ActiveStation.IsValid();
		if ( !shouldRender )
		{
			if ( _camera.IsValid() && _camera.Enabled ) _camera.Enabled = false;
			_videoReady = false;
			_freshLens = true;
			return;
		}
		if ( !_camera.IsValid() )
		{
			if ( !Scene.Camera.IsValid() ) return;
			BeginCapture();
		}
		// The click ray must come from the pose that actually supplied the LCD frame.
		if ( !_freshLens && _manualFeed && FrameTime - _lastRenderAt < .015f ) return;
		UpdateCameraPose();
		UpdateSensorPass();
		if ( _manualFeed )
		{
			try
			{
				var settings = new ViewSetup
				{
					EnableUI = false, EnableDebugOverlays = false, EnablePostprocessing = false,
					Fog = new FogSetup { Weight = 1f, Enabled = false }
				};
				_manualFeed = _camera.RenderToTexture( Snapshot, settings );
			}
			catch ( Exception error )
			{
				Log.Warning( $"Satellite camera fallback: {error.Message}" );
				_manualFeed = false;
			}
			if ( !_manualFeed )
			{
				_camera.RenderTarget = Snapshot;
				_camera.Enabled = true;
				_framesRemaining = 2;
			}
		}
		else if ( !_camera.Enabled ) _camera.Enabled = true;
		_lastRenderAt = FrameTime;
		_videoReady = true;
		if ( _framesRemaining > 0 ) --_framesRemaining;
	}

	internal float ExposureTime => _lastRenderAt;

	public void SetFeedActive( bool active )
	{
		if ( _feedActive == active ) return;
		_feedActive = active;
		ReleasePoint();
		if ( active )
		{
			OpenLocalView();
			SetThermal( true );
		}
		if ( !_camera.IsValid() ) return;
		_camera.Enabled = false;
		_videoReady = false;
		if ( active ) _framesRemaining = 2;
	}

	// Start at the player's position on the very first exposed frame, even when
	// a world panel is created a frame later or the level is still streaming.
	internal const float LocalHeight = 1650f;
	private void OpenLocalView()
	{
		_freshLens = true;
		var local = Cache.Local;
		if ( local.IsValid() )
		{
			SetViewport( _viewSize > LocalHeight ? _viewSize / LocalHeight : 1f, local.WorldPosition + Vector3.Up * 36f );
			return;
		}
		SetViewport( 1f, _mapCenter );
	}

	public void SetThermal( bool enabled )
	{
		_thermal = enabled;
	}

	internal void SetViewport( float zoom, Vector3 focus )
	{
		_requestedZoom = zoom;
		_requestedFocus = focus;
	}

	internal void RelayChanged() => _idleStationProbe = 0f;
	private void FindActiveStation()
	{
		var player = Cache.Local;
		ActiveStation = StationFor( player.IsValid() ? player.GameObject : null, true );
	}

	internal SatelliteDroneStation StationFor( GameObject user, bool advance = false )
	{
		SatelliteDroneStation own = null;
		SatelliteDroneStation shared = null;
		foreach ( var station in Scene.GetAllComponents<SatelliteDroneStation>() )
		{
			if ( !station.IsValid() || !station.Enabled || !station.Launched ) continue;
			if ( advance ) UpdateOrbit( station );
			if ( user.IsValid() && station.OperatorPlayer == user ) own = station;
			if ( !shared.IsValid() || station.LaunchedAt < shared.LaunchedAt ) shared = station;
		}
		return own ?? shared;
	}

	private void UpdateOrbit( SatelliteDroneStation station )
	{
		if ( station.IsValid() )
		{
			var launching = FrameTime < station.LaunchedAt + SatelliteDroneStation.LaunchDuration;
			var near = station.SurveyZoom > 1.01f;
			var target = near ? station.SurveyCenter : _mapCenter;
			// A high launch pad must remain below both the survey and overview orbits.
			if ( target.z < station.LaunchPosition.z ) target = target.WithZ( station.LaunchPosition.z );
			var height = near ? MathX.Clamp( 2510f + _viewSize / station.SurveyZoom * 0.46f, 2650f, 5800f ) : 6200f;
			// Join a circle near the launch pad before flying to a distant survey area.
			if ( launching ) { target = station.LaunchPosition; height = 2650f; }
			if ( launching || station.FlightStart != station.LaunchedAt ) { station.FlightCenter = target; station.FlightHeight = height; }
			station.FlightStart = station.LaunchedAt;
			var travel = target - station.FlightCenter;
			var surveyBlend = MathX.Clamp( FrameTime - station.LaunchedAt - SatelliteDroneStation.LaunchDuration, 0f, 1f );
			var step = Time.Delta * surveyBlend;
			var blend = MathX.Clamp( step * 1.3f, 0f, 1f );
			station.FlightCenter += travel.Normal * MathX.Clamp( travel.Length * blend, 0f, 1900f * step );
			station.FlightHeight += MathX.Clamp( (height - station.FlightHeight) * blend, -750f * step, 750f * step );
		}
	}

	private bool TryFrameMap( MapInstance map )
	{
		var bounds = new BBox();
		var hasBounds = false;
		var clipRoof = new BBox();
		var hasRoof = false;
		var clipWalls = 0;
		var world = !map.IsValid();
		var colliders = world ? Scene.GetAllComponents<Collider>() : map.GameObject.GetComponentsInChildren<Collider>();
		foreach ( var collider in colliders )
		{
			if ( !collider.IsValid() || collider.IsTrigger ) continue;
			if ( world && (collider.GetComponentInParent<Rigidbody>( true ).IsValid() || collider.GameObject.Tags.Has( TestStageTag )) ) continue;
			var part = collider.GetWorldBounds();
			if ( world && HorizontalSize( part ) < 256f ) continue;
			if ( !float.IsFinite( HorizontalSize( part ) ) || HorizontalSize( part ) <= 0f || !float.IsFinite( part.Size.z ) ) continue;
			// A sealed editor clip hull may sit well inside decorative sky scenery.
			// Require a broad, thin cap plus matching boundary walls, never an ordinary roof.
			if ( collider.GameObject.Name == "Clip" && collider.GameObject.Tags.Has( "world" ) )
			{
				if ( part.Size.x > 3000f && part.Size.y > 3000f && part.Size.z < 512f &&
					(!hasRoof || part.Size.x * part.Size.y > clipRoof.Size.x * clipRoof.Size.y) )
				{
					clipRoof = part;
					hasRoof = true;
				}
				else if ( part.Size.z > 3000f && (part.Size.x < 512f || part.Size.y < 512f) ) clipWalls++;
			}
			bounds = hasBounds ? bounds.AddBBox( part ) : part;
			hasBounds = true;
		}
		if ( world && !hasBounds )
		{
			foreach ( var relay in Scene.GetAllComponents<SatelliteDroneStation>() )
			{
				var span = new Vector3( 16384f, 16384f, 4096f );
				bounds = new BBox( relay.WorldPosition - span, relay.WorldPosition + span );
				hasBounds = true;
				break;
			}
			if ( !hasBounds ) return false;
		}
		// On Hammer maps the World Physics collider often reports a 0.1 unit box.
		// Its few props cannot stand in for the compiled BSP bounds.
		var baked = world ? bounds : map.Bounds;
		if ( !hasBounds ) bounds = baked;
		else if ( HorizontalSize( baked ) > 0f && float.IsFinite( baked.Size.Length ) )
			bounds = bounds.AddBBox( baked );
		_solidClip = hasRoof && clipWalls >= 4 && clipRoof.Mins.z > bounds.Mins.z + 512f;
		if ( _solidClip ) bounds = new BBox( clipRoof.Mins.WithZ( bounds.Mins.z ), clipRoof.Maxs.WithZ( clipRoof.Mins.z ) );

		var extent = HorizontalSize( bounds );
		if ( !float.IsFinite( extent ) || extent <= 0f || !float.IsFinite( bounds.Size.z ) ) return false;
		// Leave room for vertical relief and the tablet's header and footer.
		var diagonal = bounds.Size.Length;
		if ( !float.IsFinite( diagonal ) ) return false;
		_viewSize = diagonal * 1.06f;
		if ( _viewSize < 512f ) _viewSize = 512f;
		_mapCenter = bounds.Center;
		if ( _mapBounds.Mins != bounds.Mins || _mapBounds.Maxs != bounds.Maxs || !HasMap )
		{
			MapRevision++;
			if ( _feedActive ) OpenLocalView();
		}
		_sourceBounds = baked;
		_mapBounds = bounds;
		_skyCap = _solidClip || DetectSkyCap( bounds );
		// Orthographic coverage is independent of altitude. Stay below the fog
		// ceiling on large terrain rather than moving the lens into the sky.
		var altitude = bounds.Maxs.z + MathX.Clamp( _viewSize * 0.24f, 0f, 2200f ) + 512f;
		_viewPosition = new Vector3( bounds.Center.x, bounds.Center.y, altitude );
		_traceDistance = altitude - bounds.Mins.z + _viewSize + 2048f;
		return true;
	}

	// Some imported maps have a downward-only collision hit across the entire
	// top of the world mesh. Never skip a local roof or an ordinary solid ceiling.
	private bool DetectSkyCap( BBox bounds )
	{
		if ( bounds.Size.z < 512f ) return false;
		var matches = 0;
		for ( var x = 1; x <= 3; x++ )
		for ( var y = 1; y <= 3; y++ )
		{
			var top = bounds.Mins + bounds.Size * new Vector3( (x * 2 - 1) / 6f, (y * 2 - 1) / 6f, 1f );
			var above = top + Vector3.Up * 64f;
			var inside = top + Vector3.Down * 32f;
			var cap = SurveyRay( above, inside );
			if ( cap.StartedSolid || !cap.Hit || cap.Normal.z < .99f || cap.EndPosition.z < top.z - 1f ) continue;
			var reverse = SurveyRay( inside, above );
			if ( reverse.Hit || reverse.StartedSolid ) continue;
			var ground = SurveyRay( inside, top.WithZ( bounds.Mins.z - 4f ) );
			if ( ground.Hit && !ground.StartedSolid && ground.EndPosition.z < top.z - 256f ) matches++;
		}
		return matches >= 7;
	}

	private SceneTraceResult SurveyRay( Vector3 start, Vector3 end ) =>
		Scene.Trace.Ray( start, end ).WithoutTags( "player", "npc", "ragdoll", "sky", "trigger", "satellite_fx", TestStageTag ).IgnoreDynamic().Run();

	// Advance along the optical ray. Simply changing Z offsets the cursor on oblique views.
	internal Vector3 BelowSky( Vector3 origin, Vector3 direction )
	{
		if ( !_skyCap || direction.z >= -.001f ) return origin;
		var lo = _mapBounds.Mins;
		var hi = _mapBounds.Maxs;
		var z = hi.z - 2f;
		var t = origin.z > z ? (z - origin.z) / direction.z : 0f;
		// Near the edge the optical ray also enters through a vertical face
		// of the same world shell. Advance to the last entry plane, never sideways.
		var tx = EntryDistance( origin.x, direction.x, lo.x, hi.x );
		var ty = EntryDistance( origin.y, direction.y, lo.y, hi.y );
		if ( tx > t ) t = tx;
		if ( ty > t ) t = ty;
		var inside = origin + direction * t;
		return inside.z < lo.z ? origin + direction * ((lo.z - 1f - origin.z) / direction.z) : inside;
	}

	private static float EntryDistance( float origin, float direction, float min, float max )
	{
		if ( origin <= min && direction > .001f ) return (min + 2f - origin) / direction;
		if ( origin >= max && direction < -.001f ) return (max - 2f - origin) / direction;
		return 0f;
	}

	private bool OnSkyBoundary( Vector3 point ) => _skyCap &&
		(point.z >= _mapBounds.Maxs.z - 2f || point.x <= _mapBounds.Mins.x + 1f || point.x >= _mapBounds.Maxs.x - 1f ||
		point.y <= _mapBounds.Mins.y + 1f || point.y >= _mapBounds.Maxs.y - 1f);

	internal bool WithinMap( Vector3 point, float margin ) =>
		point.x >= _mapBounds.Mins.x + margin && point.y >= _mapBounds.Mins.y + margin &&
		point.x <= _mapBounds.Maxs.x - margin && point.y <= _mapBounds.Maxs.y - margin;

	internal float LimitAltitude( float wanted, float margin ) =>
		_skyCap && wanted > _mapBounds.Maxs.z - margin ? _mapBounds.Maxs.z - margin : wanted;

	private static float HorizontalSize( BBox bounds ) => bounds.Size.x > bounds.Size.y ? bounds.Size.x : bounds.Size.y;

	private void BeginCapture()
	{
		Snapshot?.Dispose();
		Snapshot = Texture.CreateRenderTarget( "satellite_map_snapshot", ImageFormat.RGBA8888, new Vector2( ImageWidth, ImageHeight ), null );
		using ( Scene.Push() )
		{
			var root = new GameObject( true, "Recon drone optical pod" );
			root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
			_camera = root.AddComponent<CameraComponent>();
		}

		_camera.IsMainCamera = false;
		_camera.Enabled = false;
		_manualFeed = true;
		_freshLens = true;
		_camera.Orthographic = true;
		_camera.OrthographicHeight = _viewSize;
		_camera.ZNear = 1f;
		_camera.ZFar = _traceDistance;
		_camera.CustomSize = new Vector2( ImageWidth, ImageHeight );
		_camera.ClearFlags = ClearFlags.All;
		_camera.BackgroundColor = new Color( .06f, .09f, .11f );
		_camera.EnablePostProcessing = false;
		// The environment cubemap measures distance from a single camera point;
		// on a wide orthographic feed it hides even terrain directly below a pixel.
		_camera.RenderExcludeTags.Add( "skybox" );
		_camera.RenderExcludeTags.Add( "viewmodel" );
		_camera.RenderExcludeTags.Add( "ui" );
		_camera.RenderExcludeTags.Add( "satellite_drone" );
		_camera.RenderExcludeTags.Add( TestStageTag );
		_camera.RenderExcludeTags.Add( "firstperson" );
		_camera.RenderExcludeTags.Add( "clouds" );
		_camera.RenderExcludeTags.Add( "cloud" );
		_camera.RenderExcludeTags.Add( "sky" );
		_camera.RenderExcludeTags.Add( "weather" );
		_camera.RenderExcludeTags.Add( "volumetric_clouds" );
		_sensor = Material.FromShader( "shaders/recon_sensor.shader" );
		_whiteHot = Material.FromShader( "shaders/recon_white_hot.shader" );
		_commands = new CommandList( "Drone video" );
		_framesRemaining = 2;
	}

	private void UpdateSensorPass()
	{
		if ( _commands is null || !_sensor.IsValid() ) return;
		_commands.Reset();
		_commands.Attributes.GrabFrameTexture( "ColorBuffer" );
		_commands.Attributes.Set( "ReconThermal", _thermal ? 1f : 0f );
		_commands.Attributes.Set( "ReconPulse", MathX.Clamp( (_shockUntil - FrameTime) * 5.55f, 0f, 1f ) );
		_commands.Blit( _sensor );
		if ( _thermal && _whiteHot.IsValid() )
		{
			foreach ( var player in Scene.GetAllComponents<Player>() )
			{
				if ( !player.IsValid() || player.Health <= 0f ) continue;
				var controller = player.GetComponent<PlayerController>( true );
				if ( controller.IsValid() ) DrawHeat( controller.Renderer );
			}
			foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
				if ( npc.IsValid() && npc.Health > 0f ) DrawHeat( npc.Renderer );
		}
		_camera.RemoveCommandList( _commands, Sandbox.Rendering.Stage.AfterPostProcess );
		_camera.AddCommandList( _commands, Sandbox.Rendering.Stage.AfterPostProcess );
	}

	internal Vector3 ClampFocus( Vector3 world ) => new Vector3( MathX.Clamp( world.x, _mapBounds.Mins.x, _mapBounds.Maxs.x ),
		MathX.Clamp( world.y, _mapBounds.Mins.y, _mapBounds.Maxs.y ), world.z );

	private void DrawHeat( Renderer renderer )
	{
		if ( !renderer.IsValid() || !renderer.Enabled ) return;
		var center = renderer.WorldPosition + Vector3.Up * 36f;
		// Reject off-screen contacts before up to three occlusion traces.
		if ( _camera.Orthographic && _camera.OrthographicHeight > 1f )
		{
			var uv = ProjectMark( center );
			var pad = 128f / _camera.OrthographicHeight;
			if ( uv.x < -pad || uv.x > 1f + pad || uv.y < -pad || uv.y > 1f + pad ) return;
		}
		// Partial cover can expose only a head or feet. The sensor shader still
		// tests depth for every pixel, including clothes and the local body.
		if ( !HeatVisible( center ) && !HeatVisible( center + Vector3.Up * 25f ) && !HeatVisible( center - Vector3.Up * 22f ) ) return;
		_commands.DrawRenderer( renderer, new RendererSetup { Material = _whiteHot, Color = Color.White } );
		foreach ( var part in renderer.GameObject.GetComponentsInChildren<SkinnedModelRenderer>() )
			if ( part != renderer && part.IsValid() && part.Enabled )
				_commands.DrawRenderer( part, new RendererSetup { Material = _whiteHot, Color = Color.White } );
	}

	private bool HeatVisible( Vector3 chest )
	{
		var direction = _camera.WorldRotation.Forward;
		var depth = Vector3.Dot( chest - _camera.WorldPosition, direction );
		if ( depth <= 0f || depth > _traceDistance ) return false;
		var from = Launching ? _camera.WorldPosition : chest - direction * depth;
		if ( !Launching ) from = BelowSky( from, direction );
		var block = Scene.Trace.Ray( chest, from ).WithoutTags( "player", "npc", "ragdoll", "sky", "trigger", "satellite_fx", "satellite_drone", TestStageTag ).Run();
		return !block.StartedSolid && !block.Hit;
	}

	internal static Vector2 ProjectContact( Vector3 offset, Rotation rotation, float height )
	{
		return new Vector2( 0.5f + Vector3.Dot( offset, rotation.Right ) / (height * FeedAspect),
			0.5f - Vector3.Dot( offset, rotation.Up ) / height );
	}

	public Rotation OrbitHeading( float time ) => HeadingFor( ActiveStation, time );
	private Rotation HeadingFor( SatelliteDroneStation station, float time ) => station.IsValid()
		? Rotation.FromYaw( station.LaunchRotation.Yaw() - 45f + (time - station.LaunchedAt - SatelliteDroneStation.LaunchDuration) * OrbitDegreesPerSecond )
		: Rotation.FromYaw( time * OrbitDegreesPerSecond );

	// The lens, the projected map and host validation share the same orbit clock.
	private Rotation SurveyRotation( SatelliteDroneStation station, float time ) =>
		HeadingFor( station, time ) * new Angles( 52f, 180f, 0f ).ToRotation();

	private Vector3 SurveyPosition( float time )
	{
		var height = _viewPosition.z - _mapCenter.z;
		var radius = height * RadiusToHeight;
		return _viewPosition + OrbitHeading( time ).Forward * radius;
	}

	public Vector3 FlightPosition( SatelliteDroneStation station, float time )
	{
		var age = time - station.LaunchedAt;
		if ( age >= SatelliteDroneStation.LaunchDuration && station.FlightStart == station.LaunchedAt && station.FlightHeight > 0f )
			return station.FlightCenter + HeadingFor( station, time ).Forward * (station.FlightHeight * RadiusToHeight) + Vector3.Up * station.FlightHeight;
		const float entryHeight = 2650f;
		var radius = entryHeight * RadiusToHeight;
		var start = station.LaunchPosition;
		if ( age < SatelliteDroneStation.SpoolTime ) return start;
		var run = age - SatelliteDroneStation.SpoolTime;
		var rail = (Rotation.FromYaw( station.LaunchRotation.Yaw() ) * SatelliteDroneStation.RailTilt()).Forward;
		if ( run < SatelliteDroneStation.SlingTime ) return start + rail * (SatelliteDroneStation.SlingTravel * SatelliteDroneStation.SlingFraction( run ));
		var exit = start + rail * SatelliteDroneStation.SlingTravel;
		var entryVelocity = rail * SatelliteDroneStation.ExitSpeed;
		if ( age < SatelliteDroneStation.ClimbStartsAt ) return exit + entryVelocity * (run - SatelliteDroneStation.SlingTime);
		var departure = exit + entryVelocity * SatelliteDroneStation.StraightTime;
		var duration = SatelliteDroneStation.LaunchDuration - SatelliteDroneStation.ClimbStartsAt;
		var t = MathX.Clamp( (age - SatelliteDroneStation.ClimbStartsAt) / duration, 0f, 1f );
		var arrival = HeadingFor( station, station.LaunchedAt + SatelliteDroneStation.LaunchDuration );
		var end = start + arrival.Forward * radius + Vector3.Up * entryHeight;
		var orbitVelocity = arrival.Left * (radius * OrbitDegreesPerSecond * 0.017453293f);
		var left = 1f - t;
		// Cubic Hermite: match rail exit speed and the moving circle's tangent at entry.
		return Vector3.Lerp( departure, end, t * t * (3f - 2f * t) ) + (entryVelocity * left - orbitVelocity * t) * (duration * t * left);
	}

	private Rotation ViewRotationAt( float time )
	{
		var orbitAim = SurveyRotation( ActiveStation, time );
		if ( !Launching ) return orbitAim;
		var t = MathX.Clamp( (time - ActiveStation.LaunchedAt) / SatelliteDroneStation.LaunchDuration, 0f, 1f );
		return Rotation.Slerp( ActiveStation.LaunchRotation, orbitAim, t );
	}

	private void UpdateCameraPose()
	{
		_camera.Orthographic = !Launching;
		if ( Launching )
		{
			_freshLens = true;
			FrameZoom = _requestedZoom;
			_frameFocus = _requestedFocus;
			FramePan = Vector2.Zero;
			var station = ActiveStation;
			var position = FlightPosition( station, FrameTime );
			var departure = Rotation.FromYaw( station.LaunchRotation.Yaw() ) * Rotation.FromPitch( 5f );
			var rise = MathX.Clamp( (FrameTime - station.LaunchedAt - SatelliteDroneStation.ClimbStartsAt) / (SatelliteDroneStation.LaunchDuration - SatelliteDroneStation.ClimbStartsAt), 0f, 1f );
			var towardGround = SurveyRotation( station, FrameTime );
			_camera.WorldRotation = Rotation.Slerp( departure, towardGround, rise * rise * (3f - 2f * rise) );
			_camera.WorldPosition = position + _camera.WorldRotation.Forward * 7f;
			_camera.FieldOfView = 74f;
			return;
		}
		var rotation = ViewRotationAt( FrameTime );
		var elapsed = MathX.Clamp( FrameTime - _lastRenderAt, .001f, .08f );
		var blend = _freshLens ? 1f : 1f - 1f / (1f + elapsed * 11f);
		_freshLens = false;
		var height = _viewSize / FrameZoom;
		var wanted = _viewSize / _requestedZoom;
		height += (wanted - height) * blend;
		FrameZoom = height > wanted - 1f && height < wanted + 1f ? _requestedZoom : _viewSize / height;
		_frameFocus = Vector3.Lerp( _frameFocus, _requestedFocus, blend );
		var pan = FrameZoom > 1f ? new Vector2( 0.5f, 0.5f ) - OverviewPoint( _frameFocus ) * FrameZoom : Vector2.Zero;
		FramePan = new Vector2( MathX.Clamp( pan.x, 1f - FrameZoom, 0f ), MathX.Clamp( pan.y, 1f - FrameZoom, 0f ) );
		// Orbit about the selected world point at the clicked pixel, even at 1x.
		if ( Tracking ) FramePan = _anchorUV - OverviewPoint( _anchor ) * FrameZoom;
		var center = (new Vector2( 0.5f, 0.5f ) - FramePan) / FrameZoom;
		var shift = FeedOffset( center, _viewSize );
		if ( Tracking ) _frameFocus = FocusOnPlane( center, _anchor.z );
		var origin = SurveyPosition( FrameTime ) + rotation.Right * shift.x + rotation.Up * shift.y;
		// Place a single final transform. Intermediate positions can leak into interpolation.
		origin -= rotation.Forward * ((rotation.Up.z * (shift.y - .5f * _viewSize / FrameZoom)) / rotation.Forward.z);
		if ( Tracking )
		{
			// Inverse of TryCaptureMark, using the same optical height as this render.
			// One point on the orthographic ray stays at exactly the press UV as heading changes.
			var offset = FeedOffset( _anchorUV, _viewSize / FrameZoom );
			origin = _anchor - rotation.Right * offset.x - rotation.Up * offset.y;
		}
		if ( Tracking || FrameZoom > 1.01f )
		{
			// Adjust only along the optical axis: screen coordinates and historical mark rays stay identical.
			var focusZ = Tracking ? _anchor.z : _frameFocus.z;
			var safeHeight = focusZ + 2800f + rotation.Up.z * height * .6f;
			var flightZ = ActiveStation.FlightCenter.z + ActiveStation.FlightHeight;
			var lensZ = MathX.Clamp( flightZ, safeHeight, safeHeight + 1100f );
			origin += rotation.Forward * ((lensZ - origin.z) / rotation.Forward.z);
		}
		_camera.WorldRotation = rotation;
		_camera.OrthographicHeight = _viewSize / FrameZoom;
		if ( !Tracking && FrameZoom > 2.0f )
		{
			// Center directly in world space to avoid loss of precision when zooming very large maps.
			var focus = Vector3.Lerp( FocusOnPlane( center, _frameFocus.z ), _frameFocus, MathX.Clamp( (FrameZoom - 2f) * .5f, 0f, 1f ) );
			var lensZ = origin.z;
			origin = focus + rotation.Forward * ((lensZ - focus.z) / rotation.Forward.z);
			FramePan = new Vector2( .5f, .5f ) - OverviewPoint( focus ) * FrameZoom;
		}
		_camera.WorldPosition = origin;
		_camera.Transform.ClearInterpolation();
	}

	internal Vector2 OverviewPoint( Vector3 world )
	{
		var view = ViewRotationAt( FrameTime );
		return ProjectContact( world - SurveyPosition( FrameTime ), view, _viewSize );
	}

	internal Vector3 FocusOnPlane( Vector2 point, float height )
	{
		var view = ViewRotationAt( FrameTime );
		var offset = FeedOffset( point, _viewSize );
		var origin = SurveyPosition( FrameTime ) + view.Right * offset.x + view.Up * offset.y;
		return origin + view.Forward * ((height - origin.z) / view.Forward.z);
	}

	internal void RegisterBlastShock( Vector3 origin, float time, float range, float force )
	{
		if ( !IsReady || force <= 0f || (_frameFocus - origin).Length > range ) return;
		_shockUntil = time + .18f;
	}

	internal static Vector2 BlastFeedMotion( float age, float phase )
	{
		if ( age < 0f || age >= 1.14f ) return Vector2.Zero;
		var decay = 1f - age / 1.14f;
		var onset = MathX.Clamp( age / 0.045f, 0f, 1f );
		var roll = Rotation.FromYaw( age * 2280f + phase ).Forward;
		var rise = Rotation.FromYaw( age * 2985f + phase ).Forward;
		return new Vector2( roll.y, rise.x * 0.78f ) * (onset * decay * decay);
	}

	public bool TryFindTarget( Vector2 point, float time, out Vector3 target )
	{
		target = default;
		if ( !HasMap || !ActiveStation.IsValid() || !float.IsFinite( time ) ||
			time < ActiveStation.LaunchedAt + SatelliteDroneStation.LaunchDuration ||
			!float.IsFinite( point.x ) || !float.IsFinite( point.y ) ||
			point.x < 0 || point.x > 1 || point.y < 0 || point.y > 1 ) return false;

		var offset = FeedOffset( point, _viewSize );
		var rotation = ViewRotationAt( time );
		var origin = SurveyPosition( time ) + rotation.Right * offset.x + rotation.Up * offset.y;
		origin -= rotation.Forward * ((rotation.Up * offset.y).z / rotation.Forward.z);
		var hit = SurveyRay( BelowSky( origin, rotation.Forward ), origin + rotation.Forward * _traceDistance );
		if ( !hit.Hit || hit.StartedSolid || OnSkyBoundary( hit.EndPosition ) ) return false;
		target = hit.EndPosition;
		return true;
	}

	internal bool TryCaptureMark( Vector2 cursor, out Vector3 target )
	{
		target = default;
		if ( !IsReady || Launching || !float.IsFinite( cursor.LengthSquared ) || cursor.x < 0f || cursor.x > 1f || cursor.y < 0f || cursor.y > 1f ) return false;
		var offset = FeedOffset( cursor, _camera.OrthographicHeight );
		var view = _camera.WorldRotation;
		var origin = _camera.WorldPosition + view.Right * offset.x + view.Up * offset.y;
		var hit = SurveyRay( BelowSky( origin, view.Forward ), origin + view.Forward * _traceDistance );
		if ( !hit.Hit || hit.StartedSolid || OnSkyBoundary( hit.EndPosition ) ) return false;
		if ( !WithinMap( hit.EndPosition, -8f ) || hit.EndPosition.z < _mapBounds.Mins.z - 8f ||
			hit.EndPosition.z > _mapBounds.Maxs.z + 8f ) return false;
		// A zoomed lens may be below a taller building or the opposite ridge.
		// Apply the same static visibility test as the host before showing a valid mark.
		var surface = VisibleSurface( hit.EndPosition, view.Forward );
		if ( !surface.Hit || surface.StartedSolid || (surface.EndPosition - hit.EndPosition).LengthSquared > 64f ) return false;
		target = hit.EndPosition;
		return true;
	}

	private SceneTraceResult VisibleSurface( Vector3 mark, Vector3 view )
	{
		var distance = (_mapBounds.Maxs.z + 64f - mark.z) / -view.z;
		return SurveyRay( BelowSky( mark - view * distance, view ), mark + view * 8f );
	}

	internal Vector2 ProjectMark( Vector3 target ) => ProjectContact( target - _camera.WorldPosition, _camera.WorldRotation, _camera.OrthographicHeight );

	internal bool TryValidateMark( GameObject user, Vector3 mark, float time, out Vector3 target )
	{
		target = default;
		var station = StationFor( user );
		if ( !HasMap || !station.IsValid() || !float.IsFinite( time ) || time < station.LaunchedAt + SatelliteDroneStation.LaunchDuration ||
			!float.IsFinite( mark.LengthSquared ) ) return false;
		const float tolerance = 8f;
		if ( mark.x < _mapBounds.Mins.x - tolerance || mark.x > _mapBounds.Maxs.x + tolerance ||
			mark.y < _mapBounds.Mins.y - tolerance || mark.y > _mapBounds.Maxs.y + tolerance ||
			mark.z < _mapBounds.Mins.z - tolerance || mark.z > _mapBounds.Maxs.z + tolerance ) return false;
		var view = SurveyRotation( station, time ).Forward;
		if ( OnSkyBoundary( mark ) ) return false;
		var surface = VisibleSurface( mark, view );
		if ( !surface.Hit || surface.StartedSolid || (surface.EndPosition - mark).LengthSquared > tolerance * tolerance ) return false;
		target = surface.EndPosition;
		return true;
	}

	public static Vector2 FeedOffset( Vector2 point, float height ) =>
		new Vector2( (point.x - 0.5f) * height * FeedAspect, (0.5f - point.y) * height );

	public Vector2 ReprojectTarget( Vector2 point, float time )
	{
		Vector3 target;
		if ( !TryFindTarget( point, time, out target ) ) return new Vector2( -1f, -1f );
		return OverviewPoint( target );
	}

	internal Vector2 ProjectGroundRadius( float radius )
	{
		var rotation = ViewRotationAt( FrameTime );
		var across = new Vector2( rotation.Right.x, rotation.Right.y ).Length;
		var down = new Vector2( rotation.Up.x, rotation.Up.y ).Length;
		return new Vector2( across / FeedAspect, down ) * (radius / _viewSize);
	}

	private void ResetCapture()
	{
		ReleasePoint();
		_skyCap = false;
		_solidClip = false;
		_videoReady = false;
		_lastRenderAt = 0f;
		if ( _camera.IsValid() )
		{
			_camera.RenderTarget = null;
			_camera.GameObject.Destroy();
		}
		Snapshot?.Dispose();
		Snapshot = null;
		_camera = null;
		_commands = null;
		_settleProbePending = false;
		ActiveStation = null;
		_map = null;
		_traceDistance = 0f;
		_nextMapProbe = 0f;
		_mapName = null;
		_framesRemaining = 0;
		_shockUntil = 0f;
		_flightStation = null;
	}

	public override void Dispose()
	{
		_cache = null;
		ResetCapture();
		base.Dispose();
	}
}
