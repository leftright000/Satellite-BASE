using Sandbox;

[Title( "Field respirator" ), Icon( "masks" )]
public sealed class SatelliteRespirator : BaseSandboxWeapon
{
	private const float FitTime = 1.62f;
	[Sync( SyncFlags.FromHost )] public bool Fitted { get; set; }
	[Sync( SyncFlags.FromHost )] public float ChangedAt { get; set; }
	private Player Wearer => GetComponentInParent<Player>( true );
	internal bool IsSealed => Fitted && Time.Now - ChangedAt >= FitTime && Wearer.IsValid() && Wearer.Health > 0f;
	private GameObject _visor;
	private float _breathPhase;
	private PlayerController _slowed;
	private float _originalSpeed;
	private float _limitedSpeed;
	private float _effort;
	private float _strapAt = -1f;
	private float _observedFitAt = -1f;
	private bool _wearAudioKnown;
	private SoundHandle _fitAudio;
	private SoundHandle _breathing;
	private SoundHandle _breathingHeavy;
	private Player _lastOwner;
	private PlayerController _posing;
	private SkinnedModelRenderer _arms;
	private bool _hidBody, _showedArms, _usedFirstPersonAnimation;
	private bool _worldModelWasVisible;

	private static float Ease( float t )
	{
		t = MathX.Clamp( t, 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	private float FitProgress()
	{
		if ( ChangedAt <= 0f ) return 0f;
		var t = MathX.Clamp( (Time.Now - ChangedAt) / FitTime, 0f, 1f );
		return Fitted ? t : 1f - t;
	}

	protected override void OnControl()
	{
		if ( IsActive && Wearer.IsValid() && Wearer.IsLocalPlayer && Input.Pressed( "attack1" ) ) ToggleFit();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ToggleFit()
	{
		var owner = Wearer;
		if ( !owner.IsValid() || owner.Network.Owner != Rpc.Caller || owner.Health <= 0f || !IsActive || Time.Now - ChangedAt < FitTime ) return;
		ChangedAt = Time.Now;
		Fitted = !Fitted;
		if ( Fitted && !owner.GetComponent<SatelliteRespiratorWear>().IsValid() )
			owner.GameObject.AddComponent<SatelliteRespiratorWear>();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var owner = Wearer;
		if ( !owner.IsValid() || !owner.GetComponent<SatelliteRespiratorWear>().IsValid() ) UpdateWear( owner );
	}

	internal void UpdateWear( Player owner )
	{
		if ( _lastOwner != owner ) { ClearWear(); _lastOwner = owner; }
		if ( !owner.IsValid() || owner.Health <= 0f )
		{
			if ( Networking.IsHost && Fitted ) { Fitted = false; ChangedAt = 0f; }
			ClearWear();
			return;
		}
		if ( !owner.IsLocalPlayer ) { ClearWear(); return; }
		UpdateFitAudio();
		var fit = FitProgress();
		if ( !Fitted && fit <= 0f ) { ClearWear( false ); return; }
		UpdateInterior( Scene.Camera, fit );
		if ( !IsSealed ) { ReleaseSprint(); return; }
		var controller = owner.GetComponent<PlayerController>();
		if ( !controller.IsValid() ) { ReleaseSprint(); return; }
		if ( _slowed != controller || controller.RunSpeed != _limitedSpeed )
		{
			if ( _slowed != controller ) ReleaseSprint();
			_slowed = controller;
			_originalSpeed = controller.RunSpeed;
		}
		var sprint = Input.Down( controller.AltMoveButton ) != controller.RunByDefault;
		var moving = controller.WishVelocity.WithZ( 0f ).Length > 1f && controller.Velocity.WithZ( 0f ).Length > controller.WalkSpeed * .65f;
		_effort = BreathingLoad( _effort, sprint && moving, Time.Delta );
		_limitedSpeed = SprintLimit( _originalSpeed, controller.WalkSpeed, _effort );
		controller.RunSpeed = _limitedSpeed;
		var heavy = Ease( (_effort - .35f) / .55f );
		if ( heavy > 0f )
		{
			if ( _breathingHeavy is null || !_breathingHeavy.IsPlaying ) _breathingHeavy = SatelliteSpatialAudio.PlayLocal( "mask_breath_heavy", 0f );
			if ( _breathingHeavy is null ) heavy = 0f;
		}
		else
		{
			_breathingHeavy?.Stop( .15f );
			_breathingHeavy = null;
		}
		if ( _breathing is null || !_breathing.IsPlaying ) _breathing = SatelliteSpatialAudio.PlayLocal( "mask_breath" );
		if ( _breathing is not null )
		{
			_breathing.Volume = (.22f + .22f * _effort) * (1f - heavy) * SatelliteSpatialAudio.Gain( "mask_breath" );
			_breathing.Pitch = (.94f + .23f * _effort) * SatelliteSpatialAudio.Pitch( "mask_breath" );
		}
		if ( _breathingHeavy is not null )
		{
			_breathingHeavy.Volume = (.22f + .22f * _effort) * heavy * SatelliteSpatialAudio.Gain( "mask_breath_heavy" );
			_breathingHeavy.Pitch = (.94f + .23f * _effort) * SatelliteSpatialAudio.Pitch( "mask_breath_heavy" );
		}
	}

	private void UpdateFitAudio()
	{
		// The first replicated state is a snapshot, not a new local fitting action.
		if ( !_wearAudioKnown )
		{
			_wearAudioKnown = true;
			_observedFitAt = _strapAt = ChangedAt;
			return;
		}
		if ( _observedFitAt != ChangedAt )
		{
			_fitAudio?.Stop( .04f );
			_fitAudio = null;
			_observedFitAt = ChangedAt;
		}
		if ( ChangedAt <= 0f || ChangedAt == _strapAt ) return;
		var age = Time.Now - ChangedAt;
		if ( age < (Fitted ? 1.19f : .12f) ) return;
		_strapAt = ChangedAt;
		if ( age >= FitTime ) return;
		_fitAudio = SatelliteSpatialAudio.PlayLocal( Fitted ? "mask_strap" : "mask_remove" );
	}

	private void ResetFitAudio()
	{
		_fitAudio?.Stop( .04f );
		_fitAudio = null;
		_wearAudioKnown = false;
		_observedFitAt = _strapAt = -1f;
	}

	internal static float BreathingLoad( float effort, bool running, float seconds ) =>
		MathX.Clamp( effort + seconds * (running ? 1f / 4.5f : -1f / 7f), 0f, 1f );

	internal static float SprintLimit( float run, float walk, float effort ) =>
		run > walk ? run - (run - walk) * (.49f + .48f * Ease( effort )) : run;

	private void UpdateInterior( CameraComponent camera, float fit )
	{
		if ( !camera.IsValid() || fit <= .62f || Wearer.Controller.ThirdPerson )
		{
			if ( _visor.IsValid() ) _visor.Enabled = false;
			return;
		}
		if ( !_visor.IsValid() || _visor.Parent != camera.GameObject )
		{
			if ( _visor.IsValid() ) _visor.Destroy();
			_visor = new GameObject( camera.GameObject, true, "Respirator / inside seal" );
			_visor.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_visor.Tags.Add( "firstperson" );
			_visor.Tags.Add( "viewmodel" );
			var renderer = _visor.AddComponent<ModelRenderer>();
			renderer.Model = Model.Load( "models/satellite_support/field/respirator_interior.vmdl" );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}
		_visor.Enabled = true;
		var edge = camera.ScreenNormalToRay( new Vector3( 1f, 0f, 0f ) ).Forward;
		var local = camera.WorldRotation.Inverse * edge;
		if ( local.x <= .001f ) return;
		var depth = camera.ZNear + 3f;
		var width = -local.y / local.x * depth;
		var height = local.z / local.x * depth;
		var seating = Ease( (fit - .62f) / .25f );
		var slack = 1f - seating;
		_breathPhase += Time.Delta * (1.7f + _effort * 1.65f);
		var breath = TacticalTabletAnimation.WaveSin( _breathPhase ) * (.004f + .006f * _effort);
		var settle = Ease( (fit - .78f) / .10f ) - Ease( (fit - .88f) / .12f );
		_visor.LocalPosition = new Vector3( 0, width * slack * .065f, height * (breath - slack * .54f + settle * .026f) );
		_visor.LocalRotation = Rotation.FromRoll( -6f * slack + .55f * settle );
		_visor.LocalScale = new Vector3( depth, width * (1f + slack * 1.30f), height * (1f + slack * 1.45f - breath) );
	}

	public override void OnCameraSetup( Player player, CameraComponent camera )
	{
		if ( !ViewModel.IsValid() ) { ReleaseHands(); return; }
		var fit = FitProgress();
		ViewModel.Enabled = ChangedAt > 0f && fit > 0f && fit < .76f && player.Health > 0f && !player.Controller.ThirdPerson;
		if ( !ViewModel.Enabled ) { ReleaseHands(); return; }
		// Let the avatar reach the grips below the frame before the rubber comes into view.
		var raise = Ease( (fit - .11f) / .27f );
		var seat = Ease( (fit - .45f) / .34f );
		var square = Ease( (fit - .18f) / .42f );
		var left = Ease( (fit - .21f) / .24f ) - Ease( (fit - .56f) / .16f );
		var right = Ease( (fit - .28f) / .24f ) - Ease( (fit - .61f) / .14f );
		var pos = Vector3.Lerp( new Vector3( 16,-4,-30 ), new Vector3( 15,.5f,-2.55f ), raise );
		pos = Vector3.Lerp( pos, new Vector3( .36f,0,-.65f ), seat );
		ViewModel.WorldPosition = camera.WorldPosition + camera.WorldRotation * pos;
		ViewModel.WorldRotation = camera.WorldRotation * Rotation.FromYaw( 14f * (1f - square) ) *
			Rotation.FromPitch( 18f * (1f - raise) - 8f * (raise - seat) ) * Rotation.FromRoll( -9f * (1f - square) + 3f * (left-right) );
		ViewModel.GetComponent<ModelRenderer>().Attributes.Set( "GripPull", new Vector2( left, right ) );
		PoseHands( player.Controller, left, right );
	}

	private void PoseHands( PlayerController controller, float left, float right )
	{
		if ( _posing != controller || _arms != controller.Renderer ) ReleaseHands();
		if ( !controller.Renderer.IsValid() ) return;
		if ( !_posing.IsValid() )
		{
			_posing = controller;
			_arms = controller.Renderer;
			_hidBody = controller.HideBodyInFirstPerson;
			_showedArms = controller.ShowArmsInFirstPerson;
			_usedFirstPersonAnimation = controller.UseFirstPersonAnimation;
			controller.HideBodyInFirstPerson = false;
			controller.ShowArmsInFirstPerson = true;
			controller.UseFirstPersonAnimation = false;
			_worldModelWasVisible = WorldModel.IsValid() && WorldModel.Enabled;
			if ( _worldModelWasVisible ) WorldModel.Enabled = false;
		}
		SetHand( "hand_left", 1f, left );
		SetHand( "hand_right", -1f, right );
	}

	private void SetHand( string hand, float side, float pull )
	{
		// IK drives the wrist, about four units behind the knuckles. Both index
		// fingers face up; each hand's finger bones curl toward the opposite palm.
		var grip = new Vector3( -3.46f - .24f * pull, side * (5.82f + .38f * pull), -5.15f + .24f * pull );
		var rotation = Rotation.LookAt( new Vector3( .61f, -side * .10f, .78f ), Vector3.Right );
		var target = new Transform( ViewModel.WorldTransform.PointToWorld( grip ), ViewModel.WorldRotation * rotation );
		_arms.Animation.Parameters.TrySet( $"ik.{hand}", _arms.WorldTransform.ToLocal( target ) );
		_arms.Animation.Parameters.TrySet( $"ik.{hand}.enabled", true );
	}

	private void ReleaseHands()
	{
		if ( _arms.IsValid() )
		{
			_arms.Animation.Parameters.TrySet( "ik.hand_left.enabled", false );
			_arms.Animation.Parameters.TrySet( "ik.hand_right.enabled", false );
		}
		if ( _posing.IsValid() )
		{
			_posing.HideBodyInFirstPerson = _hidBody;
			_posing.ShowArmsInFirstPerson = _showedArms;
			_posing.UseFirstPersonAnimation = _usedFirstPersonAnimation;
			if ( _worldModelWasVisible && WorldModel.IsValid() ) WorldModel.Enabled = true;
		}
		_posing = null;
		_arms = null;
	}

	private void ReleaseSprint()
	{
		if ( _slowed.IsValid() && _slowed.RunSpeed == _limitedSpeed ) _slowed.RunSpeed = _originalSpeed;
		_slowed = null;
		_effort = 0f;
		_breathing?.Stop( .15f );
		_breathing = null;
		_breathingHeavy?.Stop( .15f );
		_breathingHeavy = null;
	}
	private void ClearWear( bool resetAudio = true )
	{
		if ( resetAudio ) ResetFitAudio();
		else { _fitAudio?.Stop( .04f ); _fitAudio = null; }
		if ( _visor.IsValid() ) _visor.Destroy();
		_visor = null;
		_breathPhase = 0f;
		ReleaseSprint();
	}
	protected override void OnDisabled() { ReleaseHands(); if ( !Wearer.IsValid() ) ClearWear(); base.OnDisabled(); }
	protected override void OnDestroy() { ReleaseHands(); ClearWear(); base.OnDestroy(); }
}

// The inventory disables holstered weapons. The fitted mask still belongs to the player.
public sealed class SatelliteRespiratorWear : Component
{
	protected override void OnUpdate()
	{
		var player = GetComponent<Player>();
		if ( !player.IsValid() ) return;
		foreach ( var mask in GameObject.GetComponentsInChildren<SatelliteRespirator>( true ) ) mask.UpdateWear( player );
	}
}
