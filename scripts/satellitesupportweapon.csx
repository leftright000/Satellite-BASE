using Sandbox;
using System;

[Title( "Support Laptop" ), Icon( "satellite_alt" )]
public sealed class SatelliteSupportWeapon : BaseSandboxWeapon
{
	private Vector3 OpenPosition => new Vector3( 5f, 0f, -0.4f - SatelliteTabletModel.ScreenCenterZ );
	private Sandbox.WorldPanel _display;
	private SatelliteSupportPanel _mapPanel;
	private TacticalTabletAnimation _animation;
	private WorldInput _worldInput;
	private bool _cursorChanged;
	private bool _previousMouseVisible;
	private bool _ownsFeed;
	private PlayerController _operator;
	private bool _firstPersonPose;

	private void RestorePose()
	{
		if ( _operator.IsValid() ) _operator.UseFirstPersonAnimation = _firstPersonPose;
		_operator = null;
	}

	public SatelliteSupportWeapon()
	{
		HoldType = "pistol_two_handed";
		HoldFallback = "holditem";
		UsesAmmo = false;
		UsesClips = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !WorldModel.IsValid() || !IsActive ) return;
		var user = GetComponentInParent<Player>( true );
		if ( !user.IsValid() || !user.Controller.IsValid() ) return;
		var body = user.Controller.Renderer;
		if ( !body.IsValid() || !body.TryGetBoneTransform( "hand_R", out var right ) ||
			!body.TryGetBoneTransform( "hand_L", out var left ) ) return;
		var span = (right.Position - left.Position).Length;
		var mid = (right.Position + left.Position) * .5f;
		if ( span < 2f || span > 28f || (mid - user.WorldPosition).Length > 110f ) return;
		var pose = Rotation.FromYaw( body.WorldRotation.Yaw() ) * Rotation.FromPitch( 8f );
		// In noclip and during a weapon switch the graph can temporarily drop both
		// arms to the sides. Do not place the deck inside the torso in that pose.
		var reach = Vector3.Dot( mid - user.WorldPosition, pose.Forward.WithZ( 0f ).Normal );
		WorldModel.WorldRotation = pose;
		WorldModel.WorldPosition = mid + pose.Forward * MathX.Clamp( 13f - reach, 3.1f, 20f ) + pose.Up * 2.4f;
		var laptop = WorldModel.GetComponentInChildren<SatelliteTabletModel>( true );
		if ( laptop.IsValid() && laptop.LaptopSurface.IsValid() )
			laptop.LaptopSurface.LocalRotation = Rotation.FromPitch( 12f );
	}

	protected override void OnControl()
	{
		var player = GetComponentInParent<Player>( true );
		if ( !player.IsValid() || !player.IsLocalPlayer || !IsActive ) return;
		if ( _ownsFeed && !_display.IsValid() ) CloseMap();
		if ( !_display.IsValid() && Input.Pressed( "attack2" ) ) OpenMap();
		if ( _display.IsValid() ) UpdateMapControls();
	}

	private void UpdateMapControls()
	{
		Input.AnalogLook = default;
		var wheel = Input.MouseWheel;
		// Sandbox checks the slot actions separately from the wheel delta after OnControl.
		Input.MouseWheel = default;
		Input.Clear( "SlotNext" );
		Input.Clear( "SlotPrev" );

		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			CloseMap();
			return;
		}

		if ( _mapPanel is null && _display.IsValid() )
		{
			var root = _display.GetPanel();
			if ( root is not null ) _mapPanel = AttachMapPanel( root, this );
		}
		if ( wheel.y != 0f ) _mapPanel?.HandleMouseWheel( wheel );
	}

	private void OpenMap()
	{
		if ( _display.IsValid() ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() || !ViewModel.IsValid() )
		{
			Log.Warning( "Satellite support: camera or weapon viewmodel is unavailable." );
			return;
		}
		var stage = "laptop geometry";
		try
		{
			SatelliteTabletModel laptop;
			Sandbox.WorldPanel display;
			using ( Scene.Push() )
			{
				laptop = ViewModel.GetComponentInChildren<SatelliteTabletModel>( true );
				if ( !laptop.IsValid() || !laptop.EnsureCreated() || !laptop.LaptopSurface.IsValid() )
				{
					Log.Warning( "Satellite support: could not initialize laptop geometry and hinge." );
					return;
				}
				stage = "display setup";
				var screen = laptop.DisplayTemplate;
				if ( !screen.IsValid() )
				{
					screen = new GameObject( laptop.LaptopSurface, false, "Laptop display" );
					screen.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
					screen.Tags.Add( "ui" );
					laptop.DisplayTemplate = screen;
				}
				display = GetOrCreateDisplay( screen );
			}
			if ( !display.IsValid() )
			{
				Log.Warning( "Satellite support: the laptop has no Sandbox.WorldPanel component." );
				return;
			}
			stage = "pointer input";
			_previousMouseVisible = Mouse.Visible;
			_cursorChanged = true;
			Mouse.Visible = true;
			if ( !camera.GameObject.GetComponent<WorldInput>().IsValid() )
			{
				_worldInput = camera.GameObject.Components.Create<WorldInput>( true );
				_worldInput.LeftMouseAction = "attack1";
				_worldInput.RightMouseAction = "attack2";
			}
			using ( Scene.Push() )
			{
				stage = "display placement";
				_display = display;
				var screen = display.GameObject;
				screen.Parent = laptop.LaptopSurface;
				screen.LocalPosition = new Vector3( -0.282f, 0f, SatelliteTabletModel.ScreenCenterZ );
				screen.LocalRotation = Rotation.LookAt( Vector3.Backward, Vector3.Up );
				screen.LocalScale = Vector3.One;
				stage = "lid animation";
				_animation = laptop.ViewAnimation;
				if ( !_animation.IsValid() )
					_animation = laptop.GameObject.GetComponent<TacticalTabletAnimation>( true );
				screen.Enabled = true;
				if ( _animation.IsValid() )
					OpenLid( laptop.LaptopSurface );
				else
				{
					Log.Warning( "Satellite support: lid animation is missing from the viewmodel. Opening the display directly." );
					laptop.LaptopSurface.LocalRotation = Rotation.Identity;
				}
			}
			var user = GetComponentInParent<Player>( true );
			if ( user.IsValid() && user.IsLocalPlayer && user.Controller.IsValid() )
			{
				_operator = user.Controller;
				_firstPersonPose = _operator.UseFirstPersonAnimation;
				_operator.UseFirstPersonAnimation = false;
			}
			SetVideoFeed( true );
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support could not open during {stage}: {exception.Message}" );
			CloseMap();
		}
	}

	internal static Sandbox.WorldPanel GetOrCreateDisplay( GameObject screen )
	{
		var display = screen.GetComponent<Sandbox.WorldPanel>( true );
		if ( !display.IsValid() ) display = screen.Components.Create<Sandbox.WorldPanel>( true );
		// The 11 x 6.1875 active LCD fits inside the 11.6655 x 6.468 glass.
		display.PanelSize = new Vector2( 220f, 123.75f );
		display.RenderScale = 0.16f;
		display.InteractionRange = 128f;
		display.Lighting = false;
		return display;
	}

	private void OpenLid( GameObject lid )
	{
		_animation.ExternalPose = true;
		_animation.HiddenPosition = new Vector3( 17f, -5f, -7f );
		_animation.HiddenAngles = new Angles( 15f, -10f, -8f );
		_animation.OpenPosition = OpenPosition;
		_animation.OpenAngles = new Angles( 0f, 0f, 0f );
		_animation.Duration = 0.56f;
		_animation.ScreenOnTime = 0.34f;
		_animation.ArcOffset = new Vector3( 1.1f, 1.4f, 1.8f );
		_animation.OvershootOffset = new Vector3( -0.44f, 0.16f, 0.22f );
		_animation.IdleAmplitude = 0f;
		_animation.FallbackSound = "weapons/common/foley/foley_deploy_weapon_01.sound";
		_animation.Lid = lid;
		_animation.Enabled = true;
		_animation.Open();
	}

	internal static SatelliteSupportPanel AttachMapPanel( Sandbox.UI.Panel root, Component weapon )
	{
		var panel = new SatelliteSupportPanel();
		panel.Weapon = weapon;
		panel.Parent = root;
		return panel;
	}

	private void SetVideoFeed( bool active )
	{
		if ( _ownsFeed == active ) return;
		_ownsFeed = active;
		try
		{
			Scene?.Get<SatelliteMapSystem>()?.SetFeedActive( active );
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support could not change video feed state: {exception.Message}" );
		}
	}

	internal void CloseMap()
	{
		if ( _mapPanel is not null )
		{
			_mapPanel.Parent = null;
			_mapPanel.Delete( true );
		}
		_mapPanel = null;
		if ( _display.IsValid() )
		{
			var screen = _display.GameObject;
			screen.Enabled = false;
			if ( !_animation.IsValid() && screen.Parent.IsValid() )
				screen.Parent.LocalRotation = Rotation.FromPitch( -90f );
		}
		_display = null;
		if ( _animation.IsValid() ) _animation.Close();
		if ( _worldInput.IsValid() ) _worldInput.Destroy();
		_worldInput = null;
		if ( _cursorChanged ) Mouse.Visible = _previousMouseVisible;
		_cursorChanged = false;
		RestorePose();
		SetVideoFeed( false );
	}

	protected override void OnHolstered()
	{
		CloseMap();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		CloseMap();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		CloseMap();
		base.OnDestroy();
	}

	public override void OnCameraSetup( Player player, CameraComponent camera )
	{
		if ( !ViewModel.IsValid() ) return;
		if ( _animation.IsValid() )
		{
			ViewModel.WorldPosition = camera.WorldPosition + camera.WorldRotation * _animation.PosePosition;
			ViewModel.WorldRotation = camera.WorldRotation * _animation.PoseRotation;
		}
		else if ( _display.IsValid() )
		{
			ViewModel.WorldPosition = camera.WorldPosition + camera.WorldRotation * OpenPosition;
			ViewModel.WorldRotation = camera.WorldRotation;
		}
		else
		{
			ViewModel.WorldPosition = camera.WorldPosition + camera.WorldRotation * new Vector3( 17f, -5f, -7f );
			ViewModel.WorldRotation = camera.WorldRotation * new Angles( 15f, -10f, -8f ).ToRotation();
		}
	}

	internal void RequestSupport( int call, Vector3 point, float capturedAt )
	{
		// A listen server may own the inventory but not the weapon proxy.
		// Do not send a local request through the owner-only network round trip.
		if ( !Networking.IsHost ) { RequestSupportOnHost( call, point, capturedAt ); return; }
		var player = GetComponentInParent<Player>( true );
		if ( !player.IsValid() || !player.IsLocalPlayer ) return;
		var support = Scene.Get<SatelliteStrikeSystem>();
		var result = ProcessRequest( player, support, call, point, capturedAt );
		_mapPanel?.ShowResult( result, support is null ? Vector2.Zero : support.LastImpactTimes, Time.Now );
	}

	private int ProcessRequest( Player player, SatelliteStrikeSystem support, int call, Vector3 point, float capturedAt )
	{
		if ( !Networking.IsHost || support is null || player.Health <= 0 ||
			player.GetComponent<PlayerInventory>()?.ActiveWeapon != this ||
			call < (int)SatelliteCall.Artillery || call > (int)SatelliteCall.Cloud ) return SatelliteStrikeSystem.InvalidTarget;
		return support.TryCall( player, (SatelliteCall)call, point, capturedAt );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	internal void Survey( Vector3 focus, float zoom )
	{
		var player = GetComponentInParent<Player>( true );
		if ( !IsActive || !player.IsValid() || player.Network.Owner != Rpc.Caller || !float.IsFinite( focus.LengthSquared ) || !float.IsFinite( zoom ) ) return;
		var map = Scene.Get<SatelliteMapSystem>();
		if ( map is null ) return;
		var station = map.StationFor( player.GameObject );
		if ( !station.IsValid() || station.OperatorPlayer != player.GameObject ) return;
		station.SurveyCenter = map.ClampFocus( focus );
		station.SurveyZoom = MathX.Clamp( zoom, 1f, map.ViewSize / 300f );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void RequestSupportOnHost( int call, Vector3 point, float capturedAt )
	{
		var caller = Rpc.Caller;
		var player = GetComponentInParent<Player>( true );
		if ( caller is null || !player.IsValid() || player.Network.Owner != caller ) return;
		var support = Scene.Get<SatelliteStrikeSystem>();
		var result = ProcessRequest( player, support, call, point, capturedAt );
		using ( Rpc.FilterInclude( caller ) )
			ShowResult( result, support is null ? Vector2.Zero : support.LastImpactTimes, Time.Now );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowResult( int result, Vector2 impacts, float startedAt )
	{
		_mapPanel?.ShowResult( result, impacts, startedAt );
	}
}
