using Sandbox;
using Sandbox.UI;

[Title( "PILA Launcher" ), Icon( "gps_fixed" )]
public sealed class SatellitePila : BaseSandboxWeapon
{
	[Sync] public bool Aiming { get; set; }
	[Sync( SyncFlags.FromHost )] public GameObject Tracking { get; set; }
	[Sync( SyncFlags.FromHost )] public float Started { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReadyAt { get; set; }
	private const float Delay = 1.65f;
	private const float Gate = .127f;
	private float _zoom;
	private GameObject _screen;
	private PilaScope _scope;
	private Panel _shutter;
	private SoundHandle _cue;
	private SoundHandle _hiss;
	private TimeUntil _noiseRetry;
	private bool _trigger;
	private int _tone;
	private TimeUntil _scan;
	private GameObject _candidate;

	public SatellitePila() { UsesAmmo = false; UsesClips = false; }

	protected override void OnControl()
	{
		var p = GetComponentInParent<Player>( true );
		if ( !IsActive || !p.IsValid() || !p.IsLocalPlayer ) return;
		Aiming = Input.Down( "attack2" ) && p.Health > 0;
		if ( !Aiming || !(Input.Down( "attack1" ) || Input.Pressed( "attack1" )) ) _trigger = false;
		else if ( !_trigger && Tracking.IsValid() && Time.Now - Started >= Delay && Time.Now >= ReadyAt )
		{
			_trigger = true;
			FirePila();
		}
	}

	// The vehicle origin can lie close to the wheels. Use the main collision
	// volume for both the reticle and missile, excluding the small gear boxes.
	internal static Vector3 Center( GameObject target )
	{
		var point = target.WorldPosition;
		float largest = 0f;
		foreach ( var shape in target.GetComponents<Collider>() )
		{
			if ( !shape.Enabled || shape.IsTrigger ) continue;
			var bounds = shape.GetWorldBounds();
			if ( bounds.Size.LengthSquared <= largest ) continue;
			largest = bounds.Size.LengthSquared;
			point = bounds.Center;
		}
		return point;
	}

	private bool Visible( Player p, AircraftController craft, float cone )
	{
		if ( !craft.IsValid() || !craft.Enabled || !craft.Damage.IsValid() || craft.Damage.Destroyed ) return false;
		var eye = p.EyeTransform;
		var point = Center( craft.GameObject );
		var delta = point - eye.Position;
		if ( delta.Length < 40f || delta.Length > 24000f || Vector3.Dot( delta.Normal, eye.Forward ) < cone ) return false;
		var hit = Scene.Trace.Ray( eye.Position, point ).IgnoreGameObjectHierarchy( p.GameObject )
			.IgnoreGameObjectHierarchy( craft.GameObject ).WithoutTags( "satellite_fx", "trigger" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	private GameObject Find( Player p )
	{
		var eye = p.EyeTransform;
		var best = .78f;
		GameObject found = null;
		foreach ( var plane in Scene.GetAllComponents<AircraftController>() )
		{
			var dot = Vector3.Dot( (Center( plane.GameObject ) - eye.Position).Normal, eye.Forward );
			if ( dot <= best || !Visible( p, plane, best ) ) continue;
			found = plane.GameObject;
			best = dot;
		}
		return found;
	}

	private bool Inside( Player p, GameObject target ) =>
		target.IsValid() && Visible( p, target.GetComponent<AircraftController>(), 1f / new Vector3( 1f, Gate, 0f ).Length );

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost ) return;
		var p = GetComponentInParent<Player>( true );
		if ( !IsActive || !Aiming || !p.IsValid() || p.Health <= 0 || Time.Now < ReadyAt )
		{
			Tracking = null;
			return;
		}
		if ( Tracking.IsValid() && Inside( p, Tracking ) ) return;
		Tracking = null;
		if ( (float)_scan > 0f ) return;
		_scan = .07f;
		var next = Find( p );
		if ( !Inside( p, next ) ) return;
		Tracking = next;
		Started = Time.Now;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void FirePila()
	{
		var p = GetComponentInParent<Player>( true );
		if ( !IsActive || !p.IsValid() || p.Network.Owner != Rpc.Caller || p.Health <= 0 || !Aiming ||
			Time.Now < ReadyAt || Time.Now - Started < Delay || !Inside( p, Tracking ) ) return;
		var eye = p.EyeTransform;
		var muzzle = eye.Position + eye.Forward * 37f;
		var clear = Scene.Trace.Sphere( 3f, eye.Position, muzzle ).IgnoreGameObjectHierarchy( p.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( clear.Hit || clear.StartedSolid ) return;
		using var scope = Scene.Push();
		var go = new GameObject( false, "PILA missile" );
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = muzzle;
		go.WorldRotation = eye.Rotation;
		go.Tags.Add( "satellite_fx" );
		go.AddComponent<ModelRenderer>().Model = Model.Load( "models/satellite_support/verba/rocket.vmdl" );
		var shot = go.Components.Create<AircraftAbilityProjectile>();
		shot.Source = GameObject;
		shot.Owner = p.GameObject;
		shot.InitialVelocity = eye.Forward * 5500f;
		shot.PilaTarget = Tracking;
		shot.Damage = 85f;
		shot.Radius = 90f;
		shot.Impact = (int)SatelliteFx.ShellImpact;
		shot.FlightAudio = "rocket_flight";
		shot.LaunchedAt = Time.Now;
		shot.EnsureExhaustVisual();
		ReadyAt = Time.Now + ReloadTime;
		Tracking = null;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		AircraftEffects.Present( Scene, muzzle, SatelliteFx.RocketLaunch, 1.8f, 10f, eye.Forward, "pila_launch" );
	}

	private void Tone( int next )
	{
		if ( next == _tone ) return;
		_cue?.Stop( .05f );
		_tone = next;
		_cue = next == 0 ? null : SatelliteSpatialAudio.PlayLocal( next == 1 ? "pila_seek" : "pila_lock" );
	}

	private static float Ease( float phase, float from, float to )
	{
		var x = MathX.Clamp( (phase - from) / (to - from), 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	private const float ReloadTime = 4f;
	private float _stride, _motion, _run, _liftLag, _lateral;
	private float _seenReload, _lastAge;
	private GameObject _round;
	private ModelRenderer[] _steam;
	private PlayerController _posing;
	private SkinnedModelRenderer _arms;
	private bool _bodyHidden, _showArms, _firstPerson, _worldShown;

	private void Carry( PlayerController pc, CameraComponent cam, float raise, float approach, float age )
	{
		var dt = MathX.Clamp( Time.Delta, 0f, .08f );
		var velocity = pc.Velocity;
		var speed = velocity.WithZ( 0f ).Length;
		var walk = pc.WalkSpeed > 1f ? pc.WalkSpeed : 150f;
		var gait = pc.IsOnGround ? Ease( speed / walk, .04f, .94f ) : 0f;
		// The launcher follows the shoulder with a slower, bounded stride.
		var follow = dt / (.145f + dt);
		_motion = MathX.Lerp( _motion, gait, follow );
		_run = MathX.Lerp( _run, gait * Ease( speed / walk, 1.02f, 1.6f ), dt / (.22f + dt) );
		_lateral = MathX.Lerp( _lateral, MathX.Clamp( Vector3.Dot( velocity, cam.WorldRotation.Right ) / walk, -1f, 1f ), follow );
		_liftLag = MathX.Lerp( _liftLag, MathX.Clamp( velocity.z / 260f, -1f, 1f ), follow );
		_stride = (_stride + dt * (330f + 150f * _run) * _motion) % 360f;
		var cycle = Rotation.FromYaw( _stride ).Forward;
		var breath = Rotation.FromYaw( Time.Now * 82f ).Forward.y;
		var swing = cycle.y * _motion * (.17f + .16f * _run);
		var bounce = (cycle.x * cycle.x - .5f) * _motion * (.23f + .18f * _run);
		var ready = 1f - raise;
		var offset = new Vector3( 9f - 9.5f * approach, -7f + 4.1f * raise, -5f + 3.66f * raise );
		offset += new Vector3( -.85f * _run - bounce * .4f, swing + .48f * _lateral, bounce - .75f * _run + .065f * breath - .5f * _liftLag ) * ready;
		var angles = new Vector3( 7f * _run + 1.2f * bounce, 11f * _run + swing, -8f * _run - swing * 1.8f - _lateral * 3f ) * ready;
		var handling = Ease( age, .41f, 1.28f ) - Ease( age, 3.21f, 3.97f );
		var kick = Ease( age, .05f, .28f ) - Ease( age, .28f, .78f );
		var click = Ease( age, 2.85f, 2.99f ) - Ease( age, 2.99f, 3.22f );
		offset = Vector3.Lerp( offset, new Vector3( -6.5f, -10.6f, -6.4f ), handling );
		offset += new Vector3( -2f * kick - .5f * click, -.28f * click, .65f * kick );
		angles = Vector3.Lerp( angles, new Vector3( -5f, 37f, -18f ), handling );
		angles.x -= 6f * kick + 1.1f * click;
		// The supporting shoulder counters the weight transfer and the latch.
		var brace = Ease( age, 1.28f, 1.8f ) - Ease( age, 1.89f, 2.21f );
		var push = Ease( age, 1.96f, 2.27f ) - Ease( age, 2.36f, 2.72f );
		var settle = Ease( age, 3.04f, 3.17f ) - Ease( age, 3.17f, 3.44f );
		var drift = Rotation.FromYaw( age * 207f ).Forward * handling;
		offset += new Vector3( -.38f * push + .16f * settle, .23f * brace + .075f * drift.x,
			-.22f * brace + .1f * drift.y - .13f * push );
		angles += new Vector3( .63f * brace - .48f * push + .34f * settle, .54f * drift.x - .76f * push,
			1.42f * brace - 1.24f * push + .52f * drift.y + .87f * settle );
		ViewModel.WorldPosition = cam.WorldPosition + cam.WorldRotation * offset;
		ViewModel.WorldRotation = cam.WorldRotation * Rotation.From( angles.x, angles.y, angles.z );
	}

	private void ReloadVisual( PlayerController pc, float age )
	{
		if ( _seenReload != ReadyAt ) { _seenReload = ReadyAt; _lastAge = age - .02f; }
		if ( _lastAge < 1.1f && age >= 1.1f ) SatelliteSpatialAudio.PlayLocal( "mask_strap", .32f, .88f );
		if ( _lastAge < 2.03f && age >= 2.03f ) SatelliteSpatialAudio.PlayLocal( "airframe_collision_light", .17f, 1.35f );
		if ( _lastAge < 2.91f && age >= 2.91f ) SatelliteSpatialAudio.PlayLocal( "gear_lock", .26f, 1.18f );
		_lastAge = age;
		if ( age > .22f && age < 1.64f ) Steam( age );
		else ClearSteam();
		if ( age < 0.83f || age > 3.45f )
		{
			ReleaseGrip();
			return;
		}
		if ( !_round.IsValid() )
		{
			_round = new GameObject( ViewModel, true, "PILA reload round" );
			_round.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_round.NetworkMode = NetworkMode.Never;
			_round.Tags.Add( "viewmodel" );
			var mesh = _round.AddComponent<ModelRenderer>();
			mesh.Model = Model.Load( "models/satellite_support/verba/rocket.vmdl" );
			mesh.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		// First feed the round, then let the shaft slide through the grip.
		// Follow the nose to the rim before peeling the hand away.
		var lift = Ease( age, 1.06f, 1.83f );
		var align = Ease( age, 1.34f, 1.98f );
		var guide = Ease( age, 1.74f, 2.04f );
		var feed = Ease( age, 2.03f, 2.43f );
		var slide = Ease( age, 2.21f, 2.78f );
		var seat = Ease( age, 2.69f, 2.96f );
		var open = Ease( age, 2.90f, 3.08f );
		var lower = Ease( age, 3.01f, 3.38f );
		var off = 1f - lift;
		var skew = 1f - align;
		var rock = Ease( age, 1.34f, 1.65f ) - Ease( age, 1.65f, 1.94f );
		var twist = 5f * rock - 2.4f * guide + 3.7f * feed;
		var draw = 1f - Ease( age, .86f, 1.42f );
		var rot = Rotation.From( 24f * draw + 4f * off + 1.35f * rock, -5f * skew + 1.6f * rock, twist );
		var tail = new Vector3( 25.1f - 10.5f * off - 1.7f * guide - 5.8f * feed - 30.1f * slide - 6.05f * seat,
			1.4f * skew + .45f * rock, -12f * draw - 6f * off + .36f * rock );
		_round.LocalRotation = rot;
		_round.LocalPosition = tail + rot.Forward * 19.45f;
		_round.Enabled = age < 3.01f;
		// Keep the knuckles in line with the forearm while cradling the round.
		var press = Ease( age, 2.60f, 2.96f );
		var roll = Rotation.FromRoll( -12f + 6f * rock + 6f * feed - 13f * open );
		var turn = roll * Rotation.FromPitch( -10f * press - 12f * open );
		// Seat the index finger near the lip, then rotate the palm away.
		var contact = new Vector3( 6.4f + 31.7f * slide + 4.65f * seat, 0f, 0f );
		var wrist = turn * new Vector3( 1.85f, 3.85f, -1.86f );
		var grip = tail + rot * (contact + wrist + new Vector3( 1.35f, 4f, .14f ) * open );
		grip += new Vector3( -4f * lower, 5f * lower, -17f * lower );
		var hand = rot * turn * Rotation.LookAt(
			new Vector3( -.092f, -.554f, .827f ), new Vector3( .052f, -.832f, -.552f ) );
		// Keep the elbow below the sightline even if the running graph swings the shoulder forward.
		if ( !pc.Renderer.IsValid() ) return;
		var weight = Ease( age, 1.05f, 1.34f ) * (1f - Ease( age, 3.04f, 3.34f ));
		var hasShoulder = pc.Renderer.TryGetBoneTransformAnimation( "arm_upper_L", out var shoulder );
		if ( hasShoulder )
		{
			var reach = ViewModel.WorldTransform.PointToWorld( grip ) - shoulder.Position;
			if ( reach.Length > 17.4f ) ViewModel.WorldPosition -= reach.Normal * ((reach.Length - 17.4f) * weight);
		}
		Grip( pc, grip, hand );
		if ( !_arms.IsValid() || !_arms.TryGetBoneTransformAnimation( "hand_L", out var palm ) ) return;
		var target = _arms.WorldTransform.ToLocal( new Transform( ViewModel.WorldTransform.PointToWorld( grip ), ViewModel.WorldRotation * hand ) );
		if ( hasShoulder ) GuideElbow( shoulder, palm, target );
		var tension = Ease( age, 1.40f, 1.89f ) - Ease( age, 2.10f, 2.40f );
		var release = Ease( age, 2.91f, 3.17f ) - .6f * lower;
		var relax = Ease( age, 2.80f, 3.12f ) - .6f * lower;
		Curl( palm, target, "finger_thumb_0_L", "finger_thumb_1_L", "finger_thumb_2_L", new Vector3( 15f, 17f, -3f ), 1.6f, release * .75f, tension );
		Curl( palm, target, "finger_index_0_L", "finger_index_1_L", "finger_index_2_L", new Vector3( -18f, 50f, 9f ), -3.6f, release, tension );
		Curl( palm, target, "finger_middle_0_L", "finger_middle_1_L", "finger_middle_2_L", new Vector3( 11f, 29f, 5f ), 3.3f, .5f * (release + relax), tension );
		Curl( palm, target, "finger_ring_0_L", "finger_ring_1_L", "finger_ring_2_L", new Vector3( 22.5f, 16f, -6f ), 8.2f, relax, tension );
		Curl( palm, target, "finger_pinky_0_L", "finger_pinky_1_L", "finger_pinky_2_L", new Vector3( 49f, 12f, -2f ), 7.7f, relax, tension );
	}

	// Swing the existing two-bone chain around its reach axis. This preserves
	// the animation's elbow bend and arm lengths while removing the overhand flip.
	private void GuideElbow( Transform shoulder, Transform palm, Transform target )
	{
		if ( !_arms.TryGetBoneTransformAnimation( "arm_lower_L", out var elbow ) ) return;
		var axis = (palm.Position - shoulder.Position).Normal;
		var current = elbow.Position - shoulder.Position;
		var pole = ViewModel.WorldRotation * new Vector3( .1f, .52f, -1f );
		var from = current - axis * Vector3.Dot( axis, current );
		var to = pole - axis * Vector3.Dot( axis, pole );
		if ( axis.LengthSquared < .01f || from.LengthSquared < .01f || to.LengthSquared < .01f ) return;
		var swing = Rotation.LookAt( axis, to.Normal ) * Rotation.LookAt( axis, from.Normal ).Inverse;
		var basis = _arms.WorldTransform;
		var upper = shoulder.WithRotation( swing * shoulder.Rotation );
		var lower = new Transform( shoulder.Position + swing * current, swing * elbow.Rotation, elbow.Scale );
		_arms.TrySetBoneTransform( "arm_upper_L", basis.ToLocal( upper ) );
		_arms.TrySetBoneTransform( "arm_lower_L", basis.ToLocal( lower ) );
		_arms.TrySetBoneTransform( "hand_L", target );
		_fingers = true;
	}

	private bool _fingers;
	private void Curl( Transform palm, Transform target, string root, string mid, string tip, Vector3 bend, float spread, float release, float tension )
	{
		if ( !_arms.TryGetBoneTransformAnimation( root, out var a ) ||
			!_arms.TryGetBoneTransformAnimation( mid, out var b ) ||
			!_arms.TryGetBoneTransformAnimation( tip, out var c ) ) return;
		if ( root == "finger_pinky_0_L" && _arms.TryGetBoneTransformAnimation( "finger_pinky_meta_L", out var meta ) )
		{
			var arch = meta.WithRotation( meta.Rotation * Rotation.FromPitch( 35f ) );
			var shift = arch.ToWorld( meta.ToLocal( a ) ).Position - a.Position;
			_arms.TrySetBoneTransform( "finger_pinky_meta_L", target.ToWorld( palm.ToLocal( arch ) ) );
			a = a.WithPosition( a.Position + shift );
			b = b.WithPosition( b.Position + shift );
			c = c.WithPosition( c.Position + shift );
		}
		var first = a.WithRotation( a.Rotation * Rotation.FromPitch( bend.x + 23f * release - tension ) * Rotation.FromYaw( spread ) );
		var second = first.ToWorld( a.ToLocal( b ) );
		second = second.WithRotation( second.Rotation * Rotation.FromPitch( bend.y + 21f * release - tension ) );
		var end = second.ToWorld( b.ToLocal( c ) );
		end = end.WithRotation( end.Rotation * Rotation.FromPitch( bend.z + 11f * release ) );
		// Drive all three joints from one palm transform, with bone lengths from the live animation.
		
		var firstLocal = palm.ToLocal( first );
		var midLocal = palm.ToLocal( second );
		var tipLocal = palm.ToLocal( end );
		_arms.TrySetBoneTransform( root, target.ToWorld( firstLocal ) );
		_arms.TrySetBoneTransform( mid, target.ToWorld( midLocal ) );
		_arms.TrySetBoneTransform( tip, target.ToWorld( tipLocal ) );
		_fingers = true;
	}

	private void Grip( PlayerController pc, Vector3 grip, Rotation hand )
	{
		if ( _posing.IsValid() && (_posing != pc || _arms != pc.Renderer) ) ReleaseGrip();
		if ( !pc.Renderer.IsValid() ) return;
		if ( !_posing.IsValid() )
		{
			_posing = pc;
			_arms = pc.Renderer;
			_bodyHidden = pc.HideBodyInFirstPerson;
			_showArms = pc.ShowArmsInFirstPerson;
			_firstPerson = pc.UseFirstPersonAnimation;
			_worldShown = WorldModel.IsValid() && WorldModel.Enabled;
			pc.HideBodyInFirstPerson = false;
			pc.ShowArmsInFirstPerson = true;
			pc.UseFirstPersonAnimation = false;
			if ( _worldShown ) WorldModel.Enabled = false;
		}
		if ( !_arms.IsValid() ) return;
		var target = new Transform( ViewModel.WorldTransform.PointToWorld( grip ),
			ViewModel.WorldRotation * hand );
		_arms.Animation.Parameters.TrySet( "ik.hand_left", _arms.WorldTransform.ToLocal( target ) );
		_arms.Animation.Parameters.TrySet( "ik.hand_left.enabled", true );
		var support = new Transform( ViewModel.WorldTransform.PointToWorld( new Vector3( 7f, -1f, -5f ) ),
			ViewModel.WorldRotation * Rotation.FromPitch( -32f ) );
		_arms.Animation.Parameters.TrySet( "ik.hand_right", _arms.WorldTransform.ToLocal( support ) );
		_arms.Animation.Parameters.TrySet( "ik.hand_right.enabled", true );
	}

	private void ReleaseGrip()
	{
		if ( _round.IsValid() ) _round.Destroy();
		_round = null;
		if ( _arms.IsValid() && _fingers ) _arms.ClearPhysicsBones();
		_fingers = false;
		if ( _arms.IsValid() )
		{
			_arms.Animation.Parameters.TrySet( "ik.hand_left.enabled", false );
			_arms.Animation.Parameters.TrySet( "ik.hand_right.enabled", false );
		}
		if ( _posing.IsValid() )
		{
			_posing.HideBodyInFirstPerson = _bodyHidden;
			_posing.ShowArmsInFirstPerson = _showArms;
			_posing.UseFirstPersonAnimation = _firstPerson;
			if ( _worldShown && WorldModel.IsValid() ) WorldModel.Enabled = true;
		}
		_posing = null;
		_arms = null;
	}

	private void Steam( float age )
	{
		_steam ??= new ModelRenderer[7];
		var muzzle = ViewModel.WorldTransform.PointToWorld( Vector3.Forward * 23.45f );
		for ( int i = 0; i < _steam.Length; i++ )
		{
			float t = (age - .22f - i * .092f) / .86f;
			var puff = _steam[i];
			if ( t <= 0f || t >= 1f ) { if ( puff.IsValid() ) puff.Enabled = false; continue; }
			if ( !puff.IsValid() )
			{
				var part = new GameObject( ViewModel, true, "PILA vapor" );
				part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				part.NetworkMode = NetworkMode.Never;
				puff = SatelliteFxMesh.AddSmoke( part );
				if ( !puff.IsValid() ) continue;
				puff.Attributes.Set( "PlumeMode", -1f );
				puff.Attributes.Set( "PlumeSeed", new Vector3( i * 19, 13, 7 ) );
				_steam[i] = puff;
			}
			var drift = Rotation.FromYaw( 141f * i + t * 170f ).Forward;
			var pos = muzzle + ViewModel.WorldRotation.Forward * (1f + 11f * t) + Vector3.Up * (9f * t * t) + drift * (2.3f * t);
			puff.Enabled = true;
			SatelliteFxMesh.Smoke( puff, pos, Vector3.One * (1f + 5.2f * t), new Vector3( .91f, .95f, 1f ), .46f * (1f-t) * (1f-t) );
		}
	}
	private void ClearSteam()
	{
		if ( _steam is null ) return;
		foreach ( var puff in _steam ) if ( puff.IsValid() ) puff.GameObject.Destroy();
		_steam = null;
	}
	private PlayerController _walking;
	private float _walkBase, _walkApplied;
	private bool _runDefault;
	private string _sprintKey;

	private void AimWalk( PlayerController pc, float amount )
	{
		if ( _walking != pc || amount <= 0f ) RestoreWalk();
		if ( amount <= 0f ) return;
		if ( !_walking.IsValid() )
		{
			_walking = pc;
			_walkBase = pc.WalkSpeed;
			_runDefault = pc.RunByDefault;
			_sprintKey = pc.AltMoveButton;
			pc.RunByDefault = false;
			pc.AltMoveButton = "";
		}
		else if ( pc.WalkSpeed != _walkApplied ) _walkBase = pc.WalkSpeed;
		_walkApplied = _walkBase * (1f - .55f * amount);
		pc.WalkSpeed = _walkApplied;
	}

	private void RestoreWalk()
	{
		if ( _walking.IsValid() )
		{
			if ( _walking.WalkSpeed == _walkApplied ) _walking.WalkSpeed = _walkBase;
			if ( _walking.AltMoveButton == "" ) _walking.AltMoveButton = _sprintKey;
			if ( !_walking.RunByDefault ) _walking.RunByDefault = _runDefault;
		}
		_walking = null;
	}

	private void ResetPresentation()
	{
		ReleaseGrip();
		ClearSteam();
		_trigger = false;
		_motion = _run = _lateral = _liftLag = 0f;
		Hide();
	}

	public override void OnCameraSetup( Player player, CameraComponent camera )
	{
		if ( !player.IsLocalPlayer ) return;
		if ( player.Health <= 0 || !player.Controller.IsValid() ) { ResetPresentation(); return; }
		var age = ReloadTime - (ReadyAt - Time.Now);
		var reloading = ReadyAt > Time.Now;
		if ( reloading ) _zoom = MathX.Clamp( _zoom - Time.Delta * 4.4f, 0f, 1f );
		else _zoom = MathX.Clamp( _zoom + (Aiming ? 1.8f : -2.35f) * Time.Delta, 0f, 1f );
		var raise = Ease( _zoom, 0f, .69f );
		AimWalk( player.Controller, raise );
		var approach = Ease( _zoom, .25f, .73f );
		var shade = Ease( _zoom, .37f, .64f ) * (1f - Ease( _zoom, .72f, 1f ));
		var throughLens = _zoom >= .68f;
		camera.FieldOfView = MathX.Lerp( camera.FieldOfView, 42f, Ease( _zoom, .05f, .92f ) );
		if ( ViewModel.IsValid() )
		{
			Carry( player.Controller, camera, raise, approach, age );
			ViewModel.Enabled = !throughLens;
		}
		if ( reloading && ViewModel.IsValid() && !player.Controller.ThirdPerson ) ReloadVisual( player.Controller, age );
		else { ClearSteam(); ReleaseGrip(); }
		if ( _zoom <= 0f ) { if ( _screen.IsValid() ) Hide(); return; }
		if ( !reloading && Aiming && throughLens && (_hiss is null || !_hiss.IsPlaying) && (float)_noiseRetry <= 0f )
		{
			_noiseRetry = .3f;
			_hiss = SatelliteSpatialAudio.PlayLocal( "radio_static", .085f );
		}
		if ( !_screen.IsValid() || _scope is null || !_scope.IsValid() )
		{
			if ( _screen.IsValid() ) _screen.Destroy();
			_screen = new GameObject( GameObject, true, "PILA optics" );
			_screen.NetworkMode = NetworkMode.Never;
			_screen.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var panel = _screen.Components.Create<ScreenPanel>();
			panel.ZIndex = 25;
			var root = panel.GetPanel();
			_scope = root?.AddChild<PilaScope>();
			_shutter = root?.AddChild<Panel>();
			if ( _shutter is not null )
			{
				_shutter.Style.Position = PositionMode.Absolute;
				_shutter.Style.Width = Length.Percent( 100 );
				_shutter.Style.Height = Length.Percent( 100 );
				_shutter.Style.BackgroundColor = Color.Black;
				_shutter.Style.PointerEvents = PointerEvents.None;
			}
		}
		if ( _shutter is not null ) _shutter.Style.Opacity = shade;
		var locked = Aiming && Tracking.IsValid() && Inside( player, Tracking );
		if ( !locked && (float)_nextView <= 0f ) { _candidate = Find( player ); _nextView = .065f; }
		if ( locked ) _candidate = null;
		var progress = locked ? MathX.Clamp( (Time.Now - Started) / Delay, .001f, 1f ) : 0f;
		Tone( !locked ? 0 : progress >= 1f ? 2 : 1 );
		_scope?.Refresh( camera, locked ? Tracking : _candidate, throughLens ? 1f : 0f, progress, ReadyAt - Time.Now, Gate );
	}
	private TimeUntil _nextView;
	private void Hide()
	{
		Tone( 0 );
		_hiss?.Stop( .08f );
		_hiss = null;
		RestoreWalk();
		_zoom = 0f;
		if ( _screen.IsValid() ) _screen.Destroy();
		_scope = null;
		_shutter = null;
		_candidate = null;
	}
	protected override void OnHolstered() { if ( !IsProxy ) Aiming = false; ResetPresentation(); base.OnHolstered(); }
	protected override void OnDisabled() { ResetPresentation(); base.OnDisabled(); }
	protected override void OnDestroy() { ResetPresentation(); base.OnDestroy(); }
}
public sealed class PilaScope : Panel
{
	private Panel _ring, _box, _fill, _noise;
	private int _frame;
	private Label _range, _state, _id;
	private Panel Part( Panel parent, string css )
	{
		var p = parent.AddChild<Panel>();
		p.AddClass( css );
		return p;
	}
	private Label TextLine( string css, string text )
	{
		var label = AddChild<Label>();
		label.AddClass( css );
		label.Text = text;
		return label;
	}
	public PilaScope()
	{
		// An editor-hosted client may receive Breen sources before the stylesheet.
		if ( FileSystem.Mounted.FileExists( "Aircraft/ui/pila.scss" ) && FileSystem.Mounted.FileExists( "ui/recon/pila_grain.png" ) )
			StyleSheet.Load( "Aircraft/ui/pila.scss" );
		else StyleSheet.Parse( @".pila-optic {
 position:absolute; width:100%; height:100%; pointer-events:none;
 backdrop-filter: saturate(0) contrast(1.22) brightness(1.08);
 background-image: radial-gradient(rgba(0,0,0,0) 28%,rgba(0,0,0,.18) 49%,rgba(0,0,0,.94) 77%);
 color:white; font-family: Roboto Mono; font-size:17px; font-weight:600;
 text-shadow: 1px 1px 3px black;
 > * { position:absolute; }
 .gate { border: 2px solid rgba(255,255,255,.82); border-radius:50%; }
 .track {
  > * {position:absolute;width:21px;height:21px;border:4px solid white;}
  .tl {top:0;left:0;border-bottom:0;border-right:0;}
  .tr {top:0;right:0;border-bottom:0;border-left:0;}
  .bl {bottom:0;left:0;border-top:0;border-right:0;}
  .br {bottom:0;right:0;border-top:0;border-left:0;}
  &.solid {border:2px solid white;}
 }
 .grain { width:160%; height:180%;  background-repeat:repeat; background-size:192px 192px; opacity:.105; }
 .mode,.system {top:14%;border-top:2px solid white;padding-top:6px;}
 .mode,.ident {left:21%;}
 .system,.range {right:21%;}
 .ident,.range {bottom:16%;}
 .state {bottom:23%;width:100%; text-align:center;letter-spacing:2px;}
 .rail {bottom:21%;left:44%;width:12%;height:4px;background-color:rgba(255,255,255,.22);}
 .progress {height:100%;}
}

", true );
		AddClass( "pila-optic" );
		_noise = Part( this, "grain" );
		_ring = Part( this, "gate" );
		_box = Part( this, "track" );
		foreach ( var corner in new[] { "tl", "tr", "bl", "br" } ) Part( _box, corner );
		_fill = Part( Part( this, "rail" ), "progress" );
		TextLine( "mode", "PILA    /    IR     01" );
		TextLine( "system", "AIR    /    MONO" );
		_id = TextLine( "ident", "" );
		_range = TextLine( "range", "" );
		_state = TextLine( "state", "" );
	}
	internal void Refresh( CameraComponent cam, GameObject target, float opacity, float progress, float cooldown, float gate )
	{
		Style.Opacity = opacity;
		var frame = (int)(Time.Now * 23f);
		if ( frame != _frame )
		{
			_frame = frame;
			_noise.Style.Left = -((frame * 73) % 192);
			_noise.Style.Top = -((frame * 47) % 192);
		}
		var w = Box.Rect.Width * ScaleFromScreen;
		var h = Box.Rect.Height * ScaleFromScreen;
		var center = cam.WorldPosition + cam.WorldRotation.Forward * 1000f;
		var edge = cam.PointToScreenNormal( center + cam.WorldRotation.Right * (gate * 1000f), out var behind );
		var r = (edge.x - .5f) * w;
		_ring.Style.Left = w * .5f - r;
		_ring.Style.Top = h * .5f - r;
		_ring.Style.Width = r * 2f;
		_ring.Style.Height = r * 2f;
		var seen = target.IsValid() && target.GetComponent<AircraftController>().IsValid();
		var point = seen ? SatellitePila.Center( target ) : Vector3.Zero;
		if ( seen )
		{
			var pt = cam.PointToScreenNormal( point, out var back );
			seen = !back && pt.x > .02f && pt.x < .98f && pt.y > .03f && pt.y < .97f;
			var size = 100f - progress * 24f;
			_box.Style.Left = pt.x * w - size * .5f;
			_box.Style.Top = pt.y * h - size * .5f;
			_box.Style.Width = size;
			_box.Style.Height = size;
		}
		_box.SetClass( "solid", progress >= 1f );
		_box.Style.Display = seen ? DisplayMode.Flex : DisplayMode.None;
		_range.Text = seen ? $"RNG   {(int)((point - cam.WorldPosition).Length * .0254f)} M" : "RNG   ---- M";
		_id.Text = seen ? target.GetComponent<AircraftController>().Configuration.Name : "NO TRACK";
		_fill.Style.Width = Length.Percent( progress * 100f );
		_state.Text = cooldown > 0 ? $"RELOAD   {cooldown:0.0} S" : progress >= 1f ? "LOCKED    /    FIRE" :
			progress > 0 ? $"ACQUIRING    {(int)(progress * 100f)}%" : seen ? "CENTER TARGET" : "SEARCH";
	}
}
