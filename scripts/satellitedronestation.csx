using Sandbox;

[Title( "FPV drone relay" ), Icon( "sensors" )]
public sealed class SatelliteDroneStation : Component, Component.IPressable
{
	[Sync( SyncFlags.FromHost )] public float JammedUntil { get; set; }
	private GameObject _drone;
	[Property, Hide] public BoxCollider DockedBody { get; set; }
	[Property, Hide] public BoxCollider DockedWings { get; set; }
	private GameObject _propeller;
	private GameObject _shuttle;
	private GameObject[] _bands;
	private Model _shuttleModel;
	private float _shuttleTravel = -1f;
	private float _releaseSoundAt = -1f;
	private float _previousFlightAge = -1f;
	private SoundHandle _motor;
	private SoundHandle _dockAudio;
	private bool _launchAudioKnown;
	private bool _observedLaunched;
	public const float SpoolTime = 1.35f;
	internal const float SlingTime = 0.11f;
	internal const float SlingTravel = 36f;
	internal const float ExitSpeed = 1.5f * SlingTravel / SlingTime;
	internal const float StraightTime = 0.22f;
	internal const float ClimbStartsAt = SpoolTime + SlingTime + StraightTime;
	public const float LaunchDuration = 7.5f;
	private static Vector3 DockPosition() => new Vector3( -10f, 0f, 13.4f );
	internal static Rotation RailTilt() => Rotation.FromPitch( -9f );
	[Sync( SyncFlags.FromHost )] public float LaunchedAt { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector3 LaunchPosition { get; set; }
	[Sync( SyncFlags.FromHost )] public Rotation LaunchRotation { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Launched { get; set; }
	[Sync( SyncFlags.FromHost )] public GameObject OperatorPlayer { get; set; }
	internal Vector3 FlightCenter;
	internal float FlightHeight;
	internal float FlightStart = -1f;
	[Sync( SyncFlags.FromHost )] public Vector3 SurveyCenter { get; set; }
	[Sync( SyncFlags.FromHost )] public float SurveyZoom { get; set; }
	[Property, Hide] public float BombSmokeSeconds { get; set; } = 45f; // Fallback for relays stored in older saves.

	public Component.IPressable.Tooltip? GetTooltip( Component.IPressable.Event e )
	{
		var map = Scene.Get<SatelliteMapSystem>();
		map?.EnsureCapture();
		var user = e.Source.IsValid() ? e.Source.GameObject.GetComponentInParent<Player>( true ) : null;
		var title = !Launched && Time.Now < JammedUntil ? "EMP interference" : Launched ? (OperatorPlayer.IsValid() && user.IsValid() && OperatorPlayer != user.GameObject ? "Drone in use" : "Recall Drone") : map is null ? "Relay system unavailable" : !map.HasMap ? "Waiting for map"
			: user.IsValid() && map.ActiveStation.IsValid() && map.ActiveStation.OperatorPlayer == user.GameObject ? "Recall your drone first" : "Launch Drone";
		return new Component.IPressable.Tooltip( title, "sensors", null );
	}

	public bool CanPress( Component.IPressable.Event e ) => true;

	public bool Press( Component.IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return false;
		ChangeLaunchState( e.Source.GameObject, !Launched );
		return true;
	}

	[Rpc.Host]
	private void ChangeLaunchState( GameObject source, bool launch )
	{
		if ( (launch && Time.Now < JammedUntil) || !source.IsValid() || launch == Launched ) return;
		var player = source.GetComponentInParent<Player>( true );
		if ( !player.IsValid() || player.Network.Owner != Rpc.Caller || player.Health <= 0f ) return;
		if ( (player.WorldPosition - WorldPosition).Length > 160f ) return;
		var map = Scene.Get<SatelliteMapSystem>();
		map?.EnsureCapture();
		if ( Launched )
		{
			if ( OperatorPlayer.IsValid() && OperatorPlayer != player.GameObject ) return;
			OperatorPlayer = null;
			Launched = false;
			return;
		}
		if ( map is null || !map.HasMap ) return;
		foreach ( var station in Scene.GetAllComponents<SatelliteDroneStation>() )
			if ( station.Enabled && station.Launched && station.OperatorPlayer == player.GameObject ) return;
		OperatorPlayer = player.GameObject;
		LaunchPosition = WorldTransform.PointToWorld( DockPosition() );
		LaunchRotation = WorldRotation;
		LaunchedAt = Time.Now;
		SurveyZoom = 1f;
		Launched = true;
		Scene.Get<SatelliteMapSystem>()?.RelayChanged();
	}

	protected override void OnStart()
	{
		var box = Model.Load( "models/satellite_support/chassis/chassis.vmdl" );
		if ( !box.IsValid() || box.IsError ) box = Model.Load( "models/dev/box.vmdl" );
		if ( !box.IsValid() || box.IsError ) return;
		var rubber = new Color( 0.045f, 0.058f, 0.054f );
		var stationBase = Model.Load( "models/satellite_support/relay_refresh_candidate_r01/relay_base.vmdl" );
		_shuttleModel = Model.Load( "models/satellite_support/relay_refresh_candidate_r02/relay_shuttle.vmdl" );
		if ( stationBase.IsValid() && !stationBase.IsError && _shuttleModel.IsValid() && !_shuttleModel.IsError )
			Pivot( GameObject, "Station base", Vector3.Zero ).AddComponent<ModelRenderer>().Model = stationBase;
		else
		{
			_shuttleModel = null;
			BuildLegacyBase( box, rubber );
		}
		_drone = new GameObject( GameObject, true, "Survey wing" );
		_drone.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		_drone.Tags.Add( "satellite_drone" );
		var wing = Model.Load( "models/satellite_support/relay_refresh_candidate_r01/survey_wing.vmdl" );
		var prop = Model.Load( "models/satellite_support/relay_refresh_candidate_r01/survey_propeller.vmdl" );
		if ( !wing.IsValid() || wing.IsError || !prop.IsValid() || prop.IsError )
		{
			wing = Model.Load( "models/satellite_support/field/survey_wing.vmdl" );
			prop = Model.Load( "models/satellite_support/field/survey_propeller.vmdl" );
		}
		_drone.AddComponent<ModelRenderer>().Model = wing;
		_propeller = Pivot( _drone, "Pusher propeller", new Vector3( -14.6f, 0, 0 ) );
		if ( prop.IsValid() && !prop.IsError ) _propeller.AddComponent<ModelRenderer>().Model = prop;
		else AddPart( box, "Propeller blade", Vector3.Zero, new Vector3( .52f, 9.8f, .85f ), rubber, _propeller );
		_drone.LocalPosition = DockPosition();
		_drone.LocalRotation = RailTilt();
		if ( _propeller.IsValid() ) _propeller.LocalRotation = Rotation.Identity;
		BuildSling( box );
	}

	private void BuildLegacyBase( Model box, Color rubber )
	{
		var olive = new Color( 0.18f, 0.21f, 0.14f );
		var latch = new Color( 0.8f, 0.47f, 0.13f );
		AddPart( box, "Relay case", new Vector3( -3, 0, 3 ), new Vector3( 20, 20, 6 ), olive );
		AddPart( box, "Cradle", new Vector3( 3, 0, 12 ), new Vector3( 17, 11, 1.4f ), rubber );
		var left = AddPart( box, "Left launch fork", new Vector3( 3, 7.8f, 9.2f ), new Vector3( 1.8f, 1.6f, 7.2f ), olive );
		var right = AddPart( box, "Right launch fork", new Vector3( 3, -7.8f, 9.2f ), new Vector3( 1.8f, 1.6f, 7.2f ), olive );
		left.LocalRotation = Rotation.FromRoll( -18f );
		right.LocalRotation = Rotation.FromRoll( 18f );
		for ( var side = -1; side <= 1; side += 2 )
		{
			AddPart( box, "Guide rail", new Vector3( 4, side * 3.9f, 11.8f ), new Vector3( 47, 1.1f, 1.3f ), new Color( .27f, .30f, .28f ) ).LocalRotation = RailTilt();
			AddPart( box, "Fork latch", new Vector3( 3, side * 8.8f, 12.6f ), new Vector3( 2, 1.8f, .85f ), latch );
			AddPart( box, "Case bumper", new Vector3( -3, side * 9.8f, 2.1f ), new Vector3( 19.5f, .8f, 1.2f ), rubber );
			AddPart( box, "Draw latch", new Vector3( 7.1f, side * 6.4f, 3.7f ), new Vector3( .45f, 2f, 2.4f ), rubber );
		}
		AddPart( box, "Signal indicator", new Vector3( -9, 0, 6.2f ), new Vector3( 0.8f, 1.5f, 0.3f ), new Color( 0.3f, 0.9f, 0.45f ) );
	}

	private void BuildSling( Model box )
	{
		var start = DockPosition() - RailTilt().Up * 3.55f;
		var finish = start + RailTilt().Forward * SlingTravel;
		var authored = _shuttleModel.IsValid() && !_shuttleModel.IsError;
		if ( authored )
		{
			_shuttle = Pivot( GameObject, "Sling shuttle", start );
			_shuttle.AddComponent<ModelRenderer>().Model = _shuttleModel;
		}
		else _shuttle = AddPart( box, "Sling shuttle", start, new Vector3( 3.2f, 8.8f, 1.4f ), new Color( .7f, .42f, .16f ) );
		_shuttle.LocalRotation = RailTilt();
		_bands = new GameObject[2];
		for ( var i = 0; i < 2; i++ )
		{
			var anchor = finish + Vector3.Left * (i == 0 ? -6f : 6f);
			if ( !authored ) AddPart( box, "Sling anchor", anchor - Vector3.Up * .6f, new Vector3( 2f, 2f, 2.8f ), new Color( .3f, .34f, .32f ) );
			_bands[i] = Pivot( GameObject, "Sling anchor pivot", anchor );
			AddPart( box, "Elastic band", Vector3.Forward * .5f, new Vector3( 1f, .92f, .72f ), new Color( .68f, .31f, .12f ), _bands[i] );
		}
		_shuttleTravel = -1f;
		SetShuttleTravel( 0f );
	}

	// Animation curve shared by the aircraft and the shuttle up to the release frame.
	internal static float SlingFraction( float elapsed )
	{
		var u = MathX.Clamp( elapsed / SlingTime, 0f, 1f );
		return .5f * u * u * (3f - u);
	}

	private void SetShuttleTravel( float travel )
	{
		if ( travel == _shuttleTravel ) return;
		_shuttleTravel = travel;
		_shuttle.LocalPosition = DockPosition() - RailTilt().Up * 3.55f + RailTilt().Forward * travel;
		for ( var i = 0; i < 2; i++ )
		{
			var band = _bands[i];
			var end = _shuttle.LocalPosition + Vector3.Left * (i == 0 ? -3.7f : 3.7f);
			var span = end - band.LocalPosition;
			band.LocalRotation = Rotation.LookAt( span.Normal, Vector3.Up );
			band.LocalScale = new Vector3( span.Length, 1f, 1f );
		}
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Launched && !OperatorPlayer.IsValid() ) Launched = false;
		ObserveRecallAudio();
		var docked = !Launched || Time.Now - LaunchedAt < SpoolTime;
		if ( DockedWings.IsValid() && DockedWings.Enabled != docked ) DockedWings.Enabled = docked;
		if ( DockedBody.IsValid() && DockedBody.Enabled != docked ) DockedBody.Enabled = docked;
		var map = Scene.Get<SatelliteMapSystem>();
		map?.EnsureCapture();
		if ( Networking.IsHost && Launched && map?.ActiveStation == this )
			Scene.Get<SatelliteStrikeSystem>()?.EnsureClock();
		if ( !_drone.IsValid() ) return;
		if ( !_shuttle.IsValid() ) BuildSling( Model.Load( "models/satellite_support/chassis/chassis.vmdl" ) );
		if ( !Launched || map is null || !map.HasMap )
		{
			if ( _previousFlightAge < 0f ) return;
			_drone.LocalPosition = DockPosition();
			_drone.LocalRotation = RailTilt();
			if ( _propeller.IsValid() ) _propeller.LocalRotation = Rotation.Identity;
			SetShuttleTravel( 0f );
			_previousFlightAge = -1f;
			StopMotor();
			return;
		}
		var age = Time.Now - LaunchedAt;
		var released = age - SpoolTime;
		SetShuttleTravel( SlingTravel * SlingFraction( released ) );
		if ( released >= 0f && released < .3f && _releaseSoundAt != LaunchedAt )
		{
			_releaseSoundAt = LaunchedAt;
			SatelliteSpatialAudio.Play( "sling_release", LaunchPosition );
		}
		var turn = MathX.Clamp( (age - SpoolTime) / (LaunchDuration - SpoolTime), 0f, 1f );
		var position = map.FlightPosition( this, Time.Now );
		var ahead = map.FlightPosition( this, Time.Now + 0.025f ) - position;
		if ( age >= LaunchDuration && _previousFlightAge >= 0f && age > _previousFlightAge && age - _previousFlightAge < .25f )
			ahead = position - _drone.WorldPosition;
		_previousFlightAge = age;
		_drone.WorldPosition = position;
		var facing = ahead.LengthSquared > 0.0001f ? Rotation.LookAt( ahead.Normal, Vector3.Up ) : LaunchRotation * RailTilt();
		_drone.WorldRotation = facing * Rotation.FromRoll( -12f * turn );
		var spool = MathX.Clamp( age / SpoolTime, 0f, 1f );
		if ( _propeller.IsValid() ) _propeller.LocalRotation = Rotation.FromRoll( age * 1520f * spool );
		if ( _motor is null || !_motor.IsPlaying ) _motor = SatelliteSpatialAudio.Play( "survey_motor", _drone.WorldPosition, 0.08f, 0.45f );
		if ( _motor is not null )
		{
			_motor.Position = _drone.WorldPosition;
			_motor.Volume = spool * 0.56f * SatelliteSpatialAudio.Gain( "survey_motor" );
			_motor.Pitch = (0.48f + 0.52f * spool) * SatelliteSpatialAudio.Pitch( "survey_motor" );
		}
	}

	private void ObserveRecallAudio()
	{
		if ( _launchAudioKnown && Launched != _observedLaunched )
		{
			_dockAudio?.Stop( .04f );
			_dockAudio = null;
			if ( !Launched ) _dockAudio = SatelliteSpatialAudio.Play( "drone_dock", WorldTransform.PointToWorld( DockPosition() ) );
		}
		_launchAudioKnown = true;
		_observedLaunched = Launched;
	}

	private void ResetAudio()
	{
		StopMotor();
		_dockAudio?.Stop( .04f );
		_dockAudio = null;
		_launchAudioKnown = false;
	}

	private void StopMotor() { if ( _motor is not null ) _motor.Stop( 0.22f ); _motor = null; }
	protected override void OnDisabled() => ResetAudio();
	protected override void OnDestroy() => ResetAudio();

	private GameObject Pivot( GameObject parent, string name, Vector3 position )
	{
		var part = new GameObject( parent, true, name );
		part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		if ( parent != GameObject ) part.Tags.Add( "satellite_drone" );
		part.LocalPosition = position;
		return part;
	}

	private GameObject AddPart( Model model, string name, Vector3 position, Vector3 size, Color tint, GameObject parent = null )
	{
		var part = Pivot( parent ?? GameObject, name, position );
		part.LocalScale = size / model.Bounds.Size;
		part.LocalPosition = position - model.Bounds.Center * part.LocalScale;
		var renderer = part.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.Tint = tint;
		return part;
	}
}

