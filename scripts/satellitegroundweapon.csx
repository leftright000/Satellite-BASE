// AGS-17 meshes adapted for Satellite BASE (optimised, rerigged, new optic, materials and feed).
// Receiver, trigger group, barrel and tripod by Jeyhun1985, https://sketchfab.com/3d-models/ags-17-plamya-fbx-c1d507d1b4dc40ef91809ee64dc9dd5b
// Drum and optic mount by SiMaI, https://sketchfab.com/3d-models/ags-17-fa3012ff0a4446f0bc4924ad07d7109d
// Both licensed under CC BY 4.0, https://creativecommons.org/licenses/by/4.0/
using Sandbox;

[Title( "Satellite Ground Weapon" ), Icon( "gps_fixed" )]
public sealed class SatelliteGroundWeapon : BaseChair, Local.IPlayerEvents
{
	[Sync( SyncFlags.FromHost )] public float JammedUntil { get; set; }
	[Property] public int Kind { get; set; }
	// Optional per-prefab adjustments. Zero values preserve the built-in profiles.
	[Property] public float CycleRpm { get; set; }
	[Property] public float ServiceTime { get; set; }
	[Property] public int BoxCapacity { get; set; }
	[Property] public string ReportSound { get; set; }
	[Property] public string Mechanism { get; set; }
	// Old cards inferred their animation rig from the sample name.
	internal string Rig => !string.IsNullOrWhiteSpace( Mechanism ) ? Mechanism : ReportSound switch
	{
		"sounds/st_machineguns/m1919" => "m1919",
		"sounds/st_machineguns/maxim" => "maxim",
		"sounds/st_machineguns/pkm" => "pkm",
		"sounds/st_machineguns/vickers" => "vickers",
		"sounds/st_artillery/field" => "field",
		"sounds/st_artillery/how155" => "how155",
		"sounds/st_artillery/bl8" => "bl8",
		"sounds/st_artillery/pak40" => "pak40",
		"sounds/st_artillery/zis3" => "zis3",
		_ => ReportSound
	};
	[Property] public Vector3 EjectionPort { get; set; }
	[Property] public float StartElevation { get; set; }
	[Property] public float ElevationLimit { get; set; }
	[Property] public float TravelLimit { get; set; }
	[Property] public float KickTravel { get; set; }
	[Property] public bool IntegralFeed { get; set; }
	[Property] public float FeedMotion { get; set; }
	[Property] public float FeedClearance { get; set; }
	[Property] public float RoundScale { get; set; }
	// Kind selects the action. AA variants use the common cannon impact.
	[Property] public int Variant { get; set; }
	[Property] public GameObject Tube { get; set; }
	[Property] public GameObject Belt { get; set; }
	private bool Browning => Variant == 6;
	private bool Flak => Variant == 7;
	private bool GrenadeLauncher => Variant == 8;
	private bool Oerlikon => Variant == 9;
	private bool Vierling => Variant == 10;
	private bool Twin => Kind == 1 && !Oerlikon && !Vierling;
	private static float IndexedSide( int i ) => i == 0 || i == 3 ? 1f : -1f;
	[Property] public bool LightMortar { get; set; }
	[Property] public GameObject Traverse { get; set; }
	[Property] public GameObject Cradle { get; set; }
	[Property] public GameObject Brace { get; set; }
	[Property] public GameObject Bolt { get; set; }
	[Property] public Vector3 Muzzle { get; set; }
	[Property] public Vector3 Sight { get; set; }
	[Property] public GameObject RingMount { get; set; }
	[Property] public Vector3 Ocular { get; set; }
	private bool ModelSight => Vierling && RingMount.IsValid();
	private bool HasOptics => !ModelSight && Ocular.LengthSquared > .01f;
	private ModelRenderer _lens;
	[Sync( SyncFlags.FromHost )] public float Heading { get; set; }
	[Sync( SyncFlags.FromHost )] public float Elevation { get; set; }
	[Sync( SyncFlags.FromHost )] public int Rounds { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float FiredAt { get; set; } = -100f;
	private int Capacity => BoxCapacity > 0 ? (int)MathX.Clamp( BoxCapacity, 1, 500 ) : Oerlikon ? 60 : Vierling ? 80 : GrenadeLauncher ? 29 : Browning ? 100 : Kind == 0 ? 50 : Kind == 1 ? 100 : 1;
	private float Rest => Twin ? 45f : Kind == 2 ? (LightMortar ? 49.51f : 43f) : 0f;
	// Mechanical stops are relative to the body placed with the physgun.
	private float Min => Kind == 2 ? 45f : Kind == 3 ? 0f : -5f;
	private float Max => Twin ? 48f : ElevationLimit > 0 ? MathX.Clamp( ElevationLimit, 1f, 85f ) : Oerlikon ? 73f : Vierling ? 78f : Browning ? 24f : GrenadeLauncher ? 25f : Flak ? 50f : Kind == 2 ? 68f : Kind == 1 ? 68f : Kind == 3 ? 32f : 36f;
	private float Arc => TravelLimit > 0 ? MathX.Clamp( TravelLimit, 1f, 180f ) : Kind == 2 ? 36f : 26f;
	private float YawDelta( float angle ) => Kind < 2 || Flak ? ((angle % 360f + 540f) % 360f) - 180f : angle;
	private float LimitYaw( float value ) => Kind < 2 || Flak ? YawDelta( value ) : MathX.Clamp( value, -Arc, Arc );
	private float ShotInterval => CycleRpm > 0 ? 60f / MathX.Clamp( CycleRpm, 30f, 1200f ) : Oerlikon ? .142f : Vierling ? .085f : GrenadeLauncher ? .22f : Browning ? 60f / 510f : Kind == 0 ? 60f / 575f : 60f / 400f;
	private float Speed => Oerlikon ? 26f : Vierling ? 17f : Flak ? 13f : GrenadeLauncher ? 23f : Kind == 3 ? 9f : Kind == 2 ? 22f : Kind == 1 ? 20f : 28f;
	private Player Operator => GetOccupant()?.GetComponent<Player>();
	private Player _last, _local;
	private CameraComponent _filtered;
	private float _yawRate, _pitchRate, _visualYaw, _visualPitch;
	private bool _visualReady;
	private bool _previousTrigger;

	private void RestoreView()
	{
		if ( _filtered.IsValid() ) _filtered.RenderExcludeTags.Remove( "viewmodel" );
		_filtered = null;
	}

	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera || !_local.IsValid() || Operator != _local ) return;
		if ( _filtered != camera ) RestoreView();
		if ( !camera.RenderExcludeTags.Has( "viewmodel" ) )
		{
			camera.RenderExcludeTags.Add( "viewmodel" );
			_filtered = camera;
		}
		if ( Kind == 2 && _display.IsValid() )
		{
			if ( _sightIn <= 0f )
			{
				_sightIn = .033f;
				var point = PredictImpact( _local.GameObject, out var normal );
				// Keep the marker authoritative. Only the observer camera has inertia.
				if ( normal.Length > .5f )
				{
					if ( !_hasImpact ) _viewPoint = point;
					_impact = point;
					_hasImpact = true;
					_lostSurface = .16f;
					PlaceRing( _display, point, normal );
				}
				else
				{
					if ( _ring.IsValid() ) _ring.Enabled = false;
					if ( _lostSurface <= 0f ) _hasImpact = false;
				}
			}
			if ( _hasImpact ) _viewPoint = Vector3.Lerp( _viewPoint, _impact, 1f - MathX.ExponentialDecay( 1f, 0f, .046f, Time.Delta ) );
			_viewBlend += ((_hasImpact ? _zoom : 0f) - _viewBlend) * (1f - MathX.ExponentialDecay( 1f, 0f, .041f, Time.Delta ));
		}
		var eye = CalculateEyeTransform( _local.Controller );
		if ( _local.Controller.ThirdPerson )
		{
			var back = WorldRotation * Rotation.FromYaw( _visualYaw );
			var offset = back * new Vector3( Kind == 3 ? -210f : -132f, 35f, 68f );
			var exterior = ClearView( WorldPosition, WorldPosition + offset, _local.GameObject );
			eye = new Transform( Vector3.Lerp( exterior, eye.Position, _zoom ), eye.Rotation );
		}
		if ( Kind == 2 && _viewBlend > .001f )
			eye = ImpactView( eye, _local.GameObject );
		camera.WorldPosition = eye.Position;
		camera.WorldRotation = eye.Rotation;
		var zoomFov = ModelSight ? 59f : Oerlikon ? 37f : HasOptics ? (GrenadeLauncher ? 32f : Kind == 1 ? 51f : 28f) : Flak ? 38f : Kind == 0 ? 31f : Kind == 1 ? 60f : Kind == 3 ? 57f : 58f;
		camera.FieldOfView += (zoomFov - camera.FieldOfView) * _zoom;
		if ( HasOptics ) UpdateLens( camera );
	}

	private void UpdateLens( CameraComponent camera )
	{
		if ( _zoom < .24f )
		{
			if ( _lens.IsValid() ) _lens.Enabled = false;
			return;
		}
		if ( !_lens.IsValid() || _lens.GameObject.Parent != camera.GameObject )
		{
			if ( _lens.IsValid() ) _lens.GameObject.Destroy();
			var plane = new GameObject( camera.GameObject, true, "Mounted optics" );
			plane.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			plane.NetworkMode = NetworkMode.Never;
			plane.Tags.Add( "firstperson" );
			_lens = plane.AddComponent<ModelRenderer>();
			_lens.Model = Model.Load( "models/satellite_support/fx/ground_wave.vmdl" );
			_lens.MaterialOverride = Material.Load( "materials/satellite_support/satellite_ground_lens.vmat" );
			_lens.RenderOptions.Game = false;
			_lens.RenderOptions.Overlay = true;
			SatelliteFxMesh.ConfigureProxy( _lens );
		}
		var depth = camera.ZNear + 3f;
		_lens.Enabled = true;
		_lens.LocalRotation = Rotation.FromPitch( -90f );
		_lens.LocalPosition = new Vector3( depth, 0, 0 );
		// Bounds stay in front of the camera. The overlay shader fills the viewport.
		_lens.LocalScale = Vector3.One * depth;
		_lens.Attributes.Set( "LensKind", GrenadeLauncher ? 3f : Kind == 1 ? 1f : 2f );
		_lens.Attributes.Set( "LensFit", Ramp( (_zoom - .24f) / .31f ) );
		_lens.Attributes.Set( "LensOpen", Ramp( (_zoom - .6f) / .27f ) );
	}
	private GameObject _display;
	private LineRenderer _ring;
	private Vector3 _impact, _viewPoint;
	private float _viewBlend;
	private TimeUntil _lostSurface;
	private Vector2 _pendingLook;
	private Vector3 _keyMotion;
	private bool _hasImpact;
	private TimeUntil _send, _shot, _sightIn;
	private float _queuedAt;
	private TimeSince _lastInput;
	private float _desiredYaw, _desiredPitch, _yaw, _pitch, _zoom;
	private bool _trigger, _pressed;
	private Rotation Axis => WorldRotation * new Angles( -Elevation, Heading, 0 ).ToRotation();

	[Property] public float Durability { get; set; }
	private float CapacityHp => Durability > 0f ? Durability : Kind == 3 ? 340f : Kind == 1 ? 250f : Kind == 2 ? 110f : 155f;
	[Sync( SyncFlags.FromHost )] public float IntegrityLeft { get; set; } = 1f;
	private bool _broken;

	public void ApplyMountDamage( DamageInfo hit )
	{
		if ( !Networking.IsHost || _broken || !float.IsFinite( hit.Damage ) || hit.Damage <= 0f ) return;
		var receiver = GetComponent<Prop>( true );
		if ( receiver.IsValid() ) receiver.Health = 1000000000f;
		var damage = hit.Damage;
		if ( hit.Tags.Has( "bullet" ) && damage < 80f ) damage *= .62f;
		IntegrityLeft = MathX.Clamp( IntegrityLeft - damage / CapacityHp, 0f, 1f );
		if ( IntegrityLeft > 0f ) return;

		_broken = true;
		_trigger = _pressed = false;
		var rider = GetOccupant();
		if ( rider.IsValid() ) Eject( rider );
		var position = WorldPosition + Vector3.Up * (Kind == 3 || Kind == 1 ? 26f : 15f);
		// Cosmetic burst only. Damage already came from the incoming projectile.
		ScatterParts( position );
		AircraftEffects.Present( Scene, position, SatelliteFx.ShellImpact, 3f, Kind == 3 || Kind == 1 ? 139f : 85f, ignoreHull: GameObject );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ScatterParts( Vector3 center )
	{
		if ( !Scene.Camera.IsValid() || (Scene.Camera.WorldPosition - center).LengthSquared > 4600f * 4600f ) return;
		SatelliteMountFragment.Scatter( GameObject, center );
	}

	protected override void OnStart()
	{
		base.OnStart();
		// The sight and muzzle must match the mesh even with the legacy pack mounted.
		if ( Rig == "maxim" )
		{
			Sight = new Vector3( -28,0,9.12f );
			Muzzle = new Vector3( 31.5f,0,4.34f );
		}
		var receiver = GetComponent<Prop>( true );
		if ( receiver.IsValid() ) receiver.OnPropTakeDamage = ApplyMountDamage;
		if ( Networking.IsHost ) { Elevation = StartElevation > 0f ? MathX.Clamp( StartElevation, Min, Max ) : Kind == 2 ? 61f : Oerlikon ? 12f : Vierling ? 18f : Rest; Rounds = Capacity; }
	}
	private float OperatorReach => Kind == 3 ? 150f : 102f;
	public override bool CanEnter( PlayerController player ) => !_broken && player.IsValid() && base.CanEnter( player )
		&& (player.WorldPosition - WorldPosition).Length < OperatorReach;

	// Match the aircraft fallback after another vehicle leaves native Use disabled.
	// Only the first solid mount in the player's sight can handle the press.
	private void CheckMountUse()
	{
		if ( Mouse.Visible || Input.Suppressed ) return;
		var actor = Scene.Get<SatelliteMapSystem>().Cache.Local;
		if ( !actor.IsValid() || actor.Health <= 0 ) return;
		var pc = actor.Controller;
		if ( !pc.IsValid() || pc.EnablePressing || !pc.Enabled || !pc.UseInputControls || !pc.UseCameraControls ||
			!pc.Body.IsValid() || !pc.Body.Enabled || !pc.IsOnGround || pc.Hovered.IsValid() || pc.Pressed.IsValid() ||
			(pc.WorldPosition - WorldPosition).LengthSquared >= OperatorReach * OperatorReach || pc.GetComponentInParent<BaseChair>( true ).IsValid() ||
			Player.IsHeld( actor.GameObject ) ) return;
		var eye = pc.EyeTransform;
		var hit = Scene.Trace.Ray( eye.Position, eye.Position + eye.Rotation.Forward * pc.ReachLength )
			.IgnoreGameObjectHierarchy( pc.GameObject ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( !hit.Hit || hit.StartedSolid || !hit.GameObject.IsValid() ||
			hit.GameObject.GetComponentInParent<SatelliteGroundWeapon>() != this || !CanEnter( pc ) ) return;
		var e = new Component.IPressable.Event { Source = pc };
		var hint = GetTooltip( e );
		if ( hint.HasValue && pc.Tooltips.Count == 0 ) pc.Tooltips.Add( hint.Value );
		if ( Input.Pressed( string.IsNullOrWhiteSpace( pc.UseButton ) ? "use" : pc.UseButton ) ) Press( e );
		return;
	}

	private Vector3 ClearView( Vector3 origin, Vector3 end, GameObject player )
	{
		var trace = Scene.Trace.Ray( origin, end ).Radius( 4f ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( player ).WithoutTags( "trigger", "satellite_fx" ).Run();
		return trace.Hit ? trace.EndPosition : end;
	}

	private Transform ImpactView( Transform eye, GameObject player )
	{
		var high = ClearView( eye.Position, eye.Position + Vector3.Up * 980f, player );
		var perch = ClearView( high, Vector3.Lerp( high, _viewPoint.WithZ( high.z ), .85f ), player );
		var position = Vector3.Lerp( eye.Position, perch, _viewBlend );
		return new Transform( position, Rotation.Lerp( eye.Rotation, Rotation.LookAt( _viewPoint - position ), _viewBlend ) );
	}

	private void PlaceRing( GameObject parent, Vector3 point, Vector3 normal )
	{
		if ( !_ring.IsValid() )
		{
			var obj = new GameObject( parent, true, "Mortar impact ring" );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_ring = obj.Components.Create<LineRenderer>();
			_ring.UseVectorPoints = true;
			_ring.Color = new Color( 1f, .73f, .18f );
			_ring.Width = 8f;
			_ring.CastShadows = false;
			_ring.Lighting = false;
			_ring.Additive = false;
		}
		_ring.Enabled = true;
		var plane = Rotation.LookAt( normal );
		var points = new System.Collections.Generic.List<Vector3>();
		for ( int i = 0; i <= 48; i++ )
		{
			var radial = Rotation.FromYaw( i * 7.5f ).Forward;
			points.Add( point + normal * 5f + (plane.Left * radial.x + plane.Up * radial.y) * 112f );
		}
		_ring.VectorPoints = points;
	}

	private Vector3 PredictImpact( GameObject player, out Vector3 normal )
	{
		normal = Vector3.Zero;
		var origin = WorldPosition + Axis * NextMuzzle();
		var point = origin;
		var velocity = Axis.Forward * SatelliteAircraftProjectile.GroundSpeed( Kind == 2, Elevation );
		if ( Kind == 3 )
		{
			var line = Scene.Trace.Ray( origin, origin + velocity * 12f ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( player ).WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( line.Hit ) normal = line.Normal;
			return line.EndPosition;
		}
		for ( int i = 1; i <= 60; ++i )
		{
			var next = SatelliteAircraftProjectile.DropAt( Scene.PhysicsWorld.Gravity, origin, velocity, i * .2f );
			var hit = Scene.Trace.Ray( point, next ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( player ).WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( hit.Hit )
			{
				// Refine only the contact interval. The coarse chord sits below the arc.
				var sample = point;
				for ( var step = 1; step <= 12; ++step )
				{
					var time = (i - 1) * .2f + step / 60f;
					var end = SatelliteAircraftProjectile.DropAt( Scene.PhysicsWorld.Gravity, origin, velocity, time );
					var contact = Scene.Trace.Ray( sample, end ).IgnoreGameObjectHierarchy( GameObject )
						.IgnoreGameObjectHierarchy( player ).WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
					if ( contact.Hit ) { normal = contact.Normal; return contact.EndPosition; }
					sample = end;
				}
			}
			point = next;
		}
		return point;
	}

	private void Release()
	{
		RestoreView();
		if ( _lens.IsValid() ) _lens.GameObject.Destroy();
		_lens = null;
		if ( _display.IsValid() ) _display.Destroy();
		_previousTrigger = false;
		_local = null;
		_ring = null;
		_hasImpact = false;
		_viewBlend = 0f;
		_keyMotion = Vector3.Zero;
		_pendingLook = Vector2.Zero;
	}

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) return;
		var user = Operator;
		if ( !user.IsValid() ) CheckMountUse();
		if ( !user.IsValid() || user != _local || user.Health <= 0f )
		{
			if ( _local is not null ) Release();
			if ( user.IsValid() && user.IsLocalPlayer && user.Health > 0f )
			{
				_local = user;
				_yaw = Heading; _pitch = Elevation; _zoom = 0f;
				_send = 0f; _sightIn = 0f;
				if ( Kind == 2 )
				{
					_display = new GameObject( GameObject, true, "Local mortar marker" );
					_display.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				}
			}
		}
		if ( _local.IsValid() )
		{

			var active = !Mouse.Visible && !Input.Suppressed;
			_zoom += ((active && Input.Down( "attack2" ) ? 1f : 0f) - _zoom) * (1f - MathX.ExponentialDecay( 1f, 0f, .105f, Time.Delta ));
			if ( active )
			{
				var look = Input.UsingController ? new Vector2( Input.AnalogLook.yaw, Input.AnalogLook.pitch )
					: new Vector2( -Input.MouseDelta.x, Input.MouseDelta.y ) * .105f;
				var factor = Input.Keyboard.Down( "shift" ) ? .18f : 1f - .58f * _zoom;
				if ( Kind == 2 )
				{
					// Forward drag extends range on the high arc. Preserve quick swipes.
					var move = Input.UsingController ? Input.AnalogMove : new Vector3(
						(Input.Keyboard.Down( "w" ) ? 1f : 0f) - (Input.Keyboard.Down( "s" ) ? 1f : 0f),
						(Input.Keyboard.Down( "a" ) ? 1f : 0f) - (Input.Keyboard.Down( "d" ) ? 1f : 0f), 0f );
					AimMortar( look, move, factor, Time.Delta );
				}
				else
				{
					var lead = 5f + Speed * .14f;
					_yaw = LimitYaw( Heading + MathX.Clamp( YawDelta( _yaw + look.x * factor - Heading ), -lead, lead ) );
					_pitch = MathX.Clamp( Elevation + MathX.Clamp( _pitch - look.y * factor - Elevation, -lead, lead ), Min, Max );
				}
			}
			if ( !active ) { _keyMotion = Vector3.Zero; _pendingLook = Vector2.Zero; }
			var fire = active && (Input.Down( "attack1" ) || Input.Pressed( "attack1" ));
			if ( active && ((fire && !_previousTrigger) || Input.Keyboard.Pressed( "r" )) )
				SeatAction( fire && !_previousTrigger, Input.Keyboard.Pressed( "r" ) );
			if ( _send <= 0f || fire != _previousTrigger || Input.Keyboard.Pressed( "r" ) )
			{
				_previousTrigger = fire;
				_send = .024f;
				Command( _yaw, _pitch, fire );
			}
		}
		if ( !Traverse.IsValid() || !Cradle.IsValid() ) { StopTraverse(); return; }
		if ( !_visualReady ) { _visualYaw = Heading; _visualPitch = Elevation; _visualReady = true; }
		var previousYaw = _visualYaw;
		var previousPitch = _visualPitch;
		// The host already eases the drive. In ADS a second lag displaces the
		// rendered barrel from the direction used for the shot.
		var blend = 1f - MathX.ExponentialDecay( 1f, 0f, .063f, Time.Delta );
		if ( _local.IsValid() && Kind != 2 ) blend += (1f - blend) * Ramp( _zoom );
		_visualYaw = LimitYaw( _visualYaw + YawDelta( Heading - _visualYaw ) * blend );
		_visualPitch = MathX.Clamp( _visualPitch + (Elevation - _visualPitch) * blend, Min, Max );
		var turn = YawDelta( _visualYaw - previousYaw );
		var tilt = _visualPitch - previousPitch;
		TraverseAudio( user.IsValid() && user.Health > 0f, turn, tilt );
		Traverse.LocalRotation = Rotation.FromYaw( _visualYaw );
		Impulse.Sample( this, Capacity, ShotInterval );
		// Damp the sight picture but retain the full mechanical stroke and feeding.
		// Axis, shot origins and operator input never read this visual pose.
		float damping = 1f - Ramp( _zoom );
		var kick = Impulse.Stroke;
		float flex = GrenadeLauncher ? 1.22f : Kind == 3 ? .39f : Kind == 2 ? .72f : Kind == 1 ? .46f : Browning ? .61f : .77f;
		var rock = damping * (flex * (.63f * Impulse.Rock + .52f * kick - .13f * Impulse.Return)
			+ (GrenadeLauncher ? kick * .86f : 0f));
		var yaw = Impulse.Twist * damping * flex * .43f;
		Cradle.LocalRotation = new Angles( Rest - _visualPitch - rock, yaw, yaw * .64f ).ToRotation();
		if ( ModelSight ) RingMount.LocalRotation = Rotation.FromPitch( Rest - _visualPitch );
		if ( Tube.IsValid() ) Tube.LocalPosition = Vector3.Backward * (kick * (Oerlikon ? 1.5f : 9f) - Impulse.Return * (Oerlikon ? .11f : .32f));
		var travelMax = KickTravel > 0f ? KickTravel : GrenadeLauncher ? .49f : Browning ? .38f : Kind == 3 ? 7f : Kind == 1 ? 2.2f : Kind == 2 ? .62f : .85f;
		float travelBack = Flak || Vierling || Oerlikon ? 0f : travelMax * (kick - .055f * Impulse.Return);
		Cradle.LocalPosition = Rotation.FromPitch( -_visualPitch ).Forward * -travelBack;
		Impulse.Details( damping );
		if ( Brace.IsValid() )
		{
			// Shift the bipod feet with the tube clamp and extend the support from the ground.
			var scale = LightMortar ? 1f : .7f;
			var clamp = LightMortar ? new Vector3( 18.9f, 0, 19.45f ) : new Vector3( 23f, 0, 21f ) * scale;
			var travel = Cradle.LocalPosition + Cradle.LocalRotation * clamp - clamp;
			var foot = LightMortar ? 4.37f : 7f * scale;
			var lift = MathX.Clamp( travel.z / (clamp.z + foot), -.3f, .4f );
			Brace.LocalScale = new Vector3( 1, 1, 1f + lift ) * scale;
			Brace.LocalPosition = new Vector3( travel.x, 0, foot * lift );
		}
		AnimateLoader();
	}

	private void AimMortar( Vector2 look, Vector3 move, float factor, float dt )
	{
		// Mouse deltas are displacements, so integrate once and consume the residual.
		// A held key is velocity input and needs dt even at low frame rates.
		_pendingLook += look * factor;
		var delta = _pendingLook * (1f - MathX.ExponentialDecay( 1f, 0f, .032f, dt ));
		_pendingLook -= delta;
		_keyMotion = Vector3.Lerp( _keyMotion, move * factor, 1f - MathX.ExponentialDecay( 1f, 0f, .052f, dt ) );
		_yaw = LimitYaw( _yaw + delta.x + _keyMotion.y * 22f * dt );
		_pitch = MathX.Clamp( _pitch + delta.y * .61f - _keyMotion.x * 14f * dt, Min, Max );
		if ( _yaw <= -Arc || _yaw >= Arc ) _pendingLook.x = 0f;
		if ( _pitch <= Min || _pitch >= Max ) _pendingLook.y = 0f;
	}

	private bool HasControl()
	{
		var user = Operator;
		return user.IsValid() && user.Health > 0 && Rpc.Caller is not null && user.Network.Owner == Rpc.Caller;
	}

	[Rpc.Host]
	private void SeatAction( bool press, bool reload )
	{
		if ( !HasControl() || ReadyAt > 0f ) return;
		if ( reload && Rounds < Capacity ) { BeginReload(); return; }
		if ( press && Rounds > 0 && _shot <= 0f )
		{
			_pressed = true;
			_queuedAt = Time.Now;
			_lastInput = 0;
		}
	}

	[Rpc.Host( NetFlags.Unreliable )]
	private void Command( float yaw, float pitch, bool fire )
	{
		if ( !HasControl() ) return;
		if ( !float.IsFinite( yaw ) || !float.IsFinite( pitch ) ) return;
		_desiredYaw = LimitYaw( yaw );
		_desiredPitch = MathX.Clamp( pitch, Min, Max );
		_lastInput = 0;
		_trigger = fire;
	}
	private float Drive( float error, float rate, float max, float dt )
	{
		var target = MathX.Clamp( error * 4.7f, -max, max );
		return rate + (target - rate) * (1f - MathX.ExponentialDecay( 1f, 0f, .079f, dt ));
	}

	private void AdvanceMount( float dt )
	{
		var yawError = YawDelta( _desiredYaw - Heading );
		var pitchError = _desiredPitch - Elevation;
		_yawRate = Drive( yawError, _yawRate, Kind == 2 ? Speed : Speed * 1.28f, dt );
		_pitchRate = Drive( pitchError, _pitchRate, Speed * .75f, dt );
		if ( _yawRate * dt * yawError >= yawError * yawError ) { _yawRate = 0f; Heading = _desiredYaw; }
		if ( _pitchRate * dt * pitchError >= pitchError * pitchError ) { _pitchRate = 0f; Elevation = _desiredPitch; }
		Heading = LimitYaw( Heading + _yawRate * dt );
		Elevation = MathX.Clamp( Elevation + _pitchRate * dt, Min, Max );
	}

	private float ReloadSeconds => ServiceTime > 0 ? MathX.Clamp( ServiceTime, .35f, 30f ) : Oerlikon ? 4.1f : Vierling ? 6.9f : Flak ? 4.8f : GrenadeLauncher ? 4.4f : Browning ? 4.6f : Kind == 3 ? 7.5f : Kind == 2 ? (LightMortar ? 3.4f : 4f) : Kind == 1 ? 6f : 4.2f;
	private void BeginReload() => ReadyAt = Time.Now + ReloadSeconds;

	private GameObject _feed, _load;
	internal readonly SatelliteMountImpulse Impulse = new SatelliteMountImpulse();
	private readonly SatelliteAmmoBelt _beltMotion = new SatelliteAmmoBelt();
	internal void DiscardLink( GameObject item, float direction )
	{
		Drop( item, Traverse.WorldRotation * new Vector3( Game.Random.Float( -28, 12 ), direction * Game.Random.Float( 32, 63 ), Game.Random.Float( 5, 23 ) ), false );
	}
	private float _observedShot = -100f;
	private float _audioCycle, _previousPhase;
	private bool _heardCycle;
	private TimeUntil _brassDelay, _gearHold, _gearRetry;
	private SoundHandle _gearSound;

	private bool Nearby => Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - WorldPosition).LengthSquared < 810000f;

	private void StopTraverse()
	{
		_gearSound?.Stop( .09f );
		_gearSound = null;
		_gearHold = 0f;
		_gearRetry = 0f;
	}

	private void TraverseAudio( bool occupied, float turn, float tilt )
	{
		// Mortar optics move the camera far from the operator.
		if ( !occupied || (!_local.IsValid() && !Nearby) )
		{
			if ( _gearSound is not null || _gearHold > 0f ) StopTraverse();
			return;
		}

		// In optics, replicated angles often stay unchanged for several render frames.
		// Bridge gaps and reversals without retriggering the motor or its fade-in.
		var threshold = _gearSound is null ? .0015f : .00035f;
		if ( turn * turn + tilt * tilt > threshold * threshold ) _gearHold = .16f;
		if ( _gearHold <= 0f )
		{
			if ( _gearSound is not null ) StopTraverse();
			return;
		}
		if ( _gearSound is null || !_gearSound.IsPlaying )
		{
			if ( _gearRetry > 0f ) return;
			_gearRetry = .22f;
			_gearSound = SatelliteSpatialAudio.Play( "mount_traverse", WorldPosition, .055f );
			if ( _gearSound is null ) return;
			_gearSound.Pitch = Kind == 2 ? .82f : Kind == 3 ? .67f : Kind == 1 ? .9f : 1f;
		}
		_gearSound.Position = WorldPosition;
		bool local = _local.IsValid();
		_gearSound.SpacialBlend = local ? 0f : 1f;
		_gearSound.DistanceAttenuation = !local;
		_gearSound.OcclusionEnabled = !local;
	}

	private void Cue( float at, float phase, string key )
	{
		if ( _previousPhase < at && phase >= at && phase - at < .10f && Nearby )
			SatelliteSpatialAudio.Play( key, WorldPosition );
	}

	private void LoaderAudio( float phase )
	{
		if ( phase <= 0f ) { _heardCycle = false; return; }
		if ( !_heardCycle || ReadyAt != _audioCycle )
		{
			_previousPhase = 0f;
			_audioCycle = ReadyAt;
			_heardCycle = true;
		}
		if ( Kind < 2 )
		{
			Cue( .072f, phase, "mount_release" );
			Cue( .69f, phase, "mount_insert" );
			Cue( .825f, phase, "mount_feed" );
			Cue( .934f, phase, "mount_latch" );
		}
		else if ( Kind == 2 )
		{
			Cue( .27f, phase, "mount_release" );
			Cue( .615f, phase, "mount_slide" );
		}
		else
		{
			Cue( .031f, phase, "mount_breech" );
			Cue( .665f, phase, "mount_slide" );
			Cue( .792f, phase, "mount_ram" );
			Cue( .919f, phase, "mount_latch" );
		}
		_previousPhase = phase;
	}

	// Temporary visual debris. Use a separate ring for spent brass so sustained fire
	// can't recycle an unloaded magazine before it reaches the floor.
	private readonly SatelliteMountDrop[] _drops = new SatelliteMountDrop[30];
	private int _port, _discardPort, _liveDrops;
	private readonly GameObject[] _feeds = new GameObject[4];
	private readonly GameObject[] _barrels = new GameObject[4];
	private readonly float[] _tubeShot = new float[4] { -100f, -100f, -100f, -100f };
	private bool _assembled;
	private GameObject _grenadeLinks;
	
	
	private void BindParts()
	{
		if ( _assembled && _feed.IsValid() ) return;
		foreach ( var part in (Twin ? Traverse : Cradle).Children )
		{
			switch ( part.Name )
			{
				case "gun_ammo": case "gun_mag0": case "feed_left": case "yaw_feed": _feeds[0] = part; break;
				case "gun_mag1": case "feed_right": _feeds[1] = part; break;
				case "gun_mag2": _feeds[2] = part; break;
				case "gun_mag3": _feeds[3] = part; break;
				case "feed_links": _grenadeLinks = part; break;
				case "tube_0": _barrels[0] = part; break;
				case "tube_1": _barrels[1] = part; break;
				case "tube_2": _barrels[2] = part; break;
				case "tube_3": _barrels[3] = part; break;
			}
		}
		_feed = _feeds[0];
		_assembled = _feed.IsValid();
	}

	private void Drop( GameObject from, Vector3 velocity, bool magazine )
	{
		var source = from.GetComponent<ModelRenderer>();
		if ( !source.IsValid() || !source.Model.IsValid() || source.Model.IsError ) return;
		LaunchPart( source.Model, from.WorldPosition, from.WorldRotation, from.WorldScale, velocity, magazine ? 2 : 1 );
	}

	private void LaunchPart( Model model, Vector3 pos, Rotation rot, Vector3 scale, Vector3 speed, int type )
	{
		var index = type == 0 ? _port : 18 + _discardPort;
		if ( type == 0 ) _port = (_port + 1) % 18;
		else _discardPort = (_discardPort + 1) % 12;
		var d = _drops[index];
		if ( d is null || !d.Part.IsValid() )
		{
			d = new SatelliteMountDrop();
			_drops[index] = d;
			d.Part = new GameObject( GameObject, false, "Spent casing" );
			d.Part.NetworkMode = NetworkMode.Never;
			d.Part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			d.Render = d.Part.AddComponent<ModelRenderer>();
			if ( type == 0 )
			{
				var brass = Material.Load( "models/satellite_support/ground/dshk/spent.vmat" );
				if ( brass.IsValid() && !brass.IsError ) d.Render.MaterialOverride = brass;
			}
		}
		if ( !d.Part.Enabled ) _liveDrops++;
		d.Part.Name = type == 0 ? "Spent casing" : type == 1 ? "Loose cartridge" : "Discarded magazine";
		d.Render.Model = model;
		d.Scale = scale;
		d.Offset = model.Bounds.Center * scale;
		d.Half = model.Bounds.Size * scale * .5f;
		d.Radius = d.Half.x < d.Half.y ? d.Half.x : d.Half.y;
		if ( d.Half.z < d.Radius ) d.Radius = d.Half.z;
		d.Radius = MathX.Clamp( d.Radius, .14f, 9.5f );
		d.Pos = pos + rot * d.Offset;
		d.Rot = rot;
		d.Speed = speed;
		d.Box = type == 2;
		d.Heavy = d.Box || Kind == 3;
		d.Birth = Time.Now;
		d.Life = d.Box ? 8f : type == 1 || d.Heavy ? 6f : 3.2f;
		d.Spin = new Vector3( Game.Random.Float( -340f,340f ), Game.Random.Float( 140f,460f ), Game.Random.Float( -550f,550f ) ) * (d.Heavy ? .55f : 1.65f);
		d.Sleep = false;
		d.Contacts = 0;
		d.Part.WorldScale = scale;
		d.Part.WorldPosition = pos;
		d.Part.WorldRotation = rot;
		d.Part.Enabled = true;
		d.Part.Transform.ClearInterpolation();
	}

	private void AnimateFeeds( float t )
	{
		BindParts();
		if ( !_assembled ) return;
		
		if ( GrenadeLauncher && _grenadeLinks.IsValid() )
		{
			var shift = Ramp( (Time.Now - FiredAt - .04f) / .089f );
			var pull = Ramp( (t - .048f) / .11f ) * Ramp( (.86f - t) / .19f );
			_grenadeLinks.Enabled = pull < .99f && (Rounds > 0 || t > .67f);
			_grenadeLinks.LocalPosition = Vector3.Right * ((1f - shift) * 1.68f + pull * 5.2f)
				+ new Vector3( Impulse.Sway * .13f, 0f, Impulse.Metal * .22f ) * (1f - pull);
		}
		var belt = Kind == 0 && !GrenadeLauncher && (!IntegralFeed || Rig is "m1919" or "pkm" or "vickers" or "maxim");
		if ( belt ) _beltMotion.Update( this, t, ShotInterval, Capacity );
		if ( Vierling )
		{
			// Start at ignition, independent of the later casing event.
			if ( Impulse.Active ) _tubeShot[Impulse.Channel] = FiredAt;
			for ( int i = 0; i < 4; i++ )
			{
				if ( !_barrels[i].IsValid() ) continue;
				float age = Time.Now - _tubeShot[i];
				float shift = 2.65f * SatelliteMountImpulse.Slide( age, .017f, .163f )
					- .104f * SatelliteMountImpulse.Ring( age - .157f, 13f, .131f );
				_barrels[i].LocalPosition = Vector3.Backward * shift;
			}
		}
		for ( int i = 0; i < (Vierling ? 4 : Twin ? 2 : 1); ++i )
		{
			var part = _feeds[i];
			if ( !part.IsValid() ) continue;
			var sign = IndexedSide( i );
			var phase = t - i * (Vierling ? .052f : .092f);
			var remove = Ramp( (phase - .07f) / .16f );
			var insert = Ramp( (phase - .46f) / .26f );
			var slide = remove * (1f - insert);
			var frame = Traverse.WorldRotation;
			var clear = Ramp( (phase - .065f) / .12f ) * Ramp( (.79f - phase) / .1f );
			part.LocalPosition = Vierling ? new Vector3( -2, sign*16, 0 ) * slide
				: Twin ? new Vector3( -3, sign*9, 6 ) * slide
				: Oerlikon ? new Vector3( -1, 8, 11 ) * slide
				: GrenadeLauncher ? new Vector3( -slide,-6*clear,-6*slide )
				: FeedClearance > 0f ? new Vector3( -2f*slide, -FeedClearance*clear, -(FeedClearance > 7f ? 1f : 5f)*slide )
				: new Vector3( 0, 4*clear, (Browning ? -8f : -13f) * slide );
			// Bring the replacement in from below the receiver or the outboard side.
			// Keep it at full size and stop smoothly at the latch.
			var bring = phase >= .46f ? 1f - Ramp( (phase - .46f) / .16f ) : 0f;
			if ( bring > 0f )
			{
				var offset = Vierling || Twin ? new Vector3( -7,sign * 14,-5 )
					: Oerlikon ? new Vector3( -8,12,4 )
					: GrenadeLauncher ? new Vector3( -3,-7,-3 ) : FeedClearance > 0f ? new Vector3( -5,-3,2 ) : new Vector3( -4,3,Browning ? -5 : -11 );
				part.LocalPosition += offset * bring;
			}
			part.LocalRotation = Rotation.FromPitch( (Twin ? -5f : 3f) * slide + bring * 8f );
			if ( !belt && IntegralFeed && FeedMotion > 0f )
				part.LocalPosition += Vector3.Left * (FeedMotion * (1f - Ramp( (Time.Now - FiredAt) / ShotInterval )) * (1f - slide));
			if ( belt )
			{
				// Pull the belt first. Seat the replacement box before feeding a new strip.
				float release = Ramp( (phase - .135f) / .094f ) * Ramp( (.647f - phase) / .123f );
				part.LocalPosition = _beltMotion.MoveBox( release, release, bring );
				part.LocalRotation = Rotation.FromPitch( bring * 7f );
			}
			// Boxes and drums lag behind the frame. Only the latched assembly
			// receives the impulse. Opposite magazines move less than the firing side.
			if ( Impulse.Active && phase < .08f )
			{
				float strength = 1f - Ramp( phase / .072f );
				if ( Vierling && Impulse.Channel != i ) strength *= .27f;
				if ( Twin && (Rounds & 1) != i ) strength *= .39f;
				var jolt = (Impulse.Metal * .63f + Impulse.Rock * .55f) * strength;
				var swing = Impulse.Sway * strength;
				part.LocalPosition += new Vector3( .13f * jolt, .058f * swing, -.098f * jolt );
				float scale = Vierling || Twin ? .33f : 1f;
				part.LocalRotation *= new Angles( .62f * jolt * scale, .26f * swing * scale, swing * scale * .89f ).ToRotation();
			}
			var removed = phase >= .23f && phase < .46f;
			if ( removed && part.Enabled )
			{
				var eject = Vierling ? new Vector3( i < 2 ? -28 : 23,sign*106,24 )
					: Twin ? new Vector3( -42,sign*84,13 )
					: Oerlikon ? new Vector3( -30,103,34 )
					: new Vector3( -25,GrenadeLauncher || FeedClearance > 0f ? -49 : 48,-19 );
				Drop( part, frame * eject, true );
			}
			part.Enabled = !removed;
		}
	}

	private void EjectCase()
	{
		var age = Time.Now - FiredAt;
		var delay = Kind == 3 ? .49f : Kind == 1 ? .035f : GrenadeLauncher ? .042f : Kind == 0 ? .018f : 0f;
		if ( _observedShot == FiredAt || age < delay || age >= delay + .28f ) return;
		_observedShot = FiredAt;
		var index = (Capacity - Rounds + 3) % 4;
		var side = Vierling ? IndexedSide( index ) : Rounds % 2 == 0 ? 1f : -1f;
		var big = Kind == 3;
		var scale = GrenadeLauncher ? new Vector3( 1.1f,.8f,.8f ) : Flak ? new Vector3( 4.5f,2.35f,2.35f ) : big ? new Vector3( 5.4f,2.7f,2.7f ) : Kind == 1 ? new Vector3( 2.45f,.86f,.86f ) : new Vector3( 1.41f,.49f,.49f );
		var frame = Traverse.WorldRotation;
		var bore = frame * Rotation.FromPitch( -_visualPitch );
		var port = EjectionPort.LengthSquared > 0f ? EjectionPort : Vierling ? new Vector3( -15,side*22,index == 0 || index == 2 ? -9 : 9 )
			: Oerlikon ? new Vector3( -9,-2,-4 )
			: Flak ? new Vector3( -45,0,0 ) : Browning ? new Vector3( -3,0,1 )
			: GrenadeLauncher ? new Vector3( 3,2,0 ) : big ? new Vector3( -36,0,0 ) : new Vector3( -4,-3,2 );
		var start = Cradle.WorldPosition + Cradle.WorldRotation * port;
		// Avoid intersecting the side crank, feed tray and box on the water-cooled mounts.
		var under = Rig is "maxim" or "vickers";
		if ( under )
			start = Cradle.WorldPosition + Cradle.WorldRotation * new Vector3( -5.8f, 0, Rig == "maxim" ? .94f : -1f );
		if ( Kind == 1 || Kind == 3 ) start = _breech.Port( start ) - bore.Forward * (big ? 3f : 1f);
		if ( Kind == 0 && Nearby && age < delay + .12f )
		{
			var cycle = SatelliteSpatialAudio.Play( "mount_cycle", start );
			if ( cycle is not null )
			{
				cycle.Pitch *= (.97f + (Rounds % 5) * .014f) * (GrenadeLauncher ? .81f : 1.06f);
				cycle.Volume *= GrenadeLauncher ? .93f : .58f;
			}
		}
		var speed = frame * (under ? new Vector3( -14, Game.Random.Float( -9,9 ), -57 ) : Browning ? new Vector3( -24,-32,-53 ) : GrenadeLauncher ? new Vector3( 12,91,51 )
			: big ? new Vector3( -112,-62,86 )
			: Vierling ? new Vector3( -49,side*Game.Random.Float( 115,151 ),75 )
			: Twin ? new Vector3( -137,side*Game.Random.Float( 64,89 ),Game.Random.Float( 125,153 ) )
			: new Vector3( -52,-Game.Random.Float( 95,125 ),Game.Random.Float( 92,118 ) ));
		if ( !_caseModel.IsValid() ) _caseModel = Model.Load( "weapons/ammo/40mm_grenade/40mm_grenade_casing.vmdl" );
		if ( _caseModel.IsValid() && !_caseModel.IsError ) LaunchPart( _caseModel, start, bore, scale, speed, 0 );
	}
	private Model _caseModel;

	private void StepDrops()
	{
		if ( _liveDrops == 0 ) return;
		var gravity = Scene.PhysicsWorld.Gravity;
		var count = 0;
		foreach ( var d in _drops )
		{
			if ( d is null || !d.Part.IsValid() || !d.Part.Enabled ) continue;
			var age = Time.Now - d.Birth;
			if ( age >= d.Life ) { d.Part.Enabled = false; continue; }
			count++;
			var remaining = MathX.Clamp( Time.Delta, 0f, .14f );
			if ( age <= 0f ) continue;
			while ( !d.Sleep && remaining > 0f )
			{
				var dt = MathX.Clamp( remaining, 0f, .023f );
				remaining -= dt;
				var end = SatelliteAircraftProjectile.DropAt( gravity, d.Pos, d.Speed, dt );
				var hit = Scene.Trace.Sphere( d.Radius, d.Pos, end ).IgnoreGameObjectHierarchy( GameObject )
					.WithoutTags( "player", "trigger", "satellite_fx" ).Run();
				d.Rot *= new Angles( d.Spin.x * dt, d.Spin.y * dt, d.Spin.z * dt ).ToRotation();
				d.Speed += gravity * dt;
				if ( hit.StartedSolid )
				{
					// Recover shallow overlap when an impact starts inside the sweep margin.
					// Trace the local surface from above, including the first bounce on a slope.
					var pad = Vector3.Up * (d.Radius + 1.5f);
					hit = Scene.Trace.Ray( d.Pos + pad, end - pad ).IgnoreGameObjectHierarchy( GameObject )
						.WithoutTags( "player", "trigger", "satellite_fx" ).Run();
					if ( hit.StartedSolid || !hit.Hit ) { d.Part.Enabled = false; break; }
					d.Contacts = 2;
				}
				if ( !hit.Hit ) { d.Pos = end; continue; }
				var normal = hit.Normal;
				var into = Vector3.Dot( d.Speed, normal );
				var tangent = d.Speed - normal * into;
				if ( d.Contacts == 0 && _brassDelay <= 0f && Nearby && into < -28f )
				{
					SatelliteSpatialAudio.Play( d.Box ? "mount_metal_drop" : Kind == 3 ? "mount_case" : "mount_brass", hit.EndPosition + normal * 2f );
					_brassDelay = .074f;
				}
				d.Contacts++;
				if ( normal.z > .55f && (d.Contacts >= 3 || into > -58f || (d.Heavy && d.Contacts >= 2)) )
				{
					// Rest on a broad face, pivoting around the mesh center even for
					// magazines authored with the weapon's origin far outside the mesh.
					var along = d.Rot.Forward - normal * Vector3.Dot( d.Rot.Forward, normal );
					if ( along.LengthSquared < .01f ) along = Vector3.Cross( normal, Vector3.Right );
					d.Rest = Rotation.LookAt( along.Normal, normal );
					if ( d.Box && d.Half.x < d.Half.y && d.Half.x < d.Half.z ) d.Rest *= Rotation.FromPitch( 90f );
					else if ( d.Box && d.Half.y < d.Half.z ) d.Rest *= Rotation.FromRoll( 90f );
					d.Normal = normal;
					d.Pos = hit.HitPosition;
					d.Sleep = true;
				}
				else
				{
					d.Speed = tangent * (d.Heavy ? .46f : .69f) - normal * (into * (d.Heavy ? .24f : .39f));
					d.Spin *= -.46f;
					d.Pos = hit.EndPosition + normal * .32f;
				}
			}
			if ( !d.Part.Enabled ) continue;
			var size = Ramp( (d.Life - age) / .32f );
			var center = d.Pos;
			if ( d.Sleep )
			{
				d.Rot = Rotation.Slerp( d.Rot, d.Rest, 1f - MathX.ExponentialDecay( 1f, 0f, .046f, Time.Delta ) );
				var support = Vector3.Dot( (d.Rot.Inverse * d.Normal).Abs(), d.Half );
				center += d.Normal * (.025f + support * size);
			}
			d.Part.WorldScale = d.Scale * size;
			d.Part.WorldRotation = d.Rot;
			d.Part.WorldPosition = center - d.Rot * (d.Offset * size);
		}
		_liveDrops = count;
	}

	private static float Ramp( float x )
	{
		x = MathX.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	private GameObject LocalPart( string name, string model, float scale )
	{
		var part = new GameObject( GameObject, true, name );
		part.NetworkMode = NetworkMode.Never;
		part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		part.LocalScale = Vector3.One * scale;
		var render = part.AddComponent<ModelRenderer>();
		render.Model = Model.Load( model );
		if ( name == "Loading round" ) render.Tint = new Color( .23f, .25f, .14f );
		return part;
	}

	private readonly SatelliteMountedBreech _breech = new SatelliteMountedBreech();
	private bool _loaderResting;
	private void AnimateLoader()
	{
		// Commit one final pose even for remote guns before suspending their idle loader.
		bool resting = ReadyAt <= 0f && Time.Now - FiredAt > 1f && !_local.IsValid() && !Nearby;
		if ( _loaderResting && resting ) { StepDrops(); return; }
		_loaderResting = resting;
		var remaining = ReadyAt - Time.Now;
		var t = remaining > 0f ? MathX.Clamp( 1f - remaining / ReloadSeconds, 0f, 1f ) : 0f;
		var lockBack = Ramp( t * 9f ) * Ramp( (.96f - t) * 11f );
		if ( Bolt.IsValid() )
		{
			var phase = (Time.Now - FiredAt) / MathX.Clamp( ShotInterval * .91f, .056f, .212f );
			var travel = Ramp( phase / .26f ) * Ramp( (1f - phase) / .58f );
			var back = travel * (GrenadeLauncher ? 1.34f : 1.69f);
			if ( Rig is "maxim" or "vickers" )
			{
				bool maxim = Rig == "maxim";
				var pin = new Vector3( -8, -2.23f, maxim ? 4.34f : 1.72f );
				var angle = (travel * (maxim ? 47f : 56f) - Impulse.Return * 3f) * (1f - lockBack) + lockBack * 55f;
				Bolt.LocalRotation = Rotation.FromPitch( angle );
				Bolt.LocalPosition = pin - Bolt.LocalRotation * pin;
			}
			else
				Bolt.LocalPosition = Vector3.Backward * (back * (1f - lockBack) + lockBack * (GrenadeLauncher ? 2.1f : 2.8f));
		}
		LoaderAudio( t );
		if ( Kind == 1 || Kind == 3 ) _breech.Update( this, t, Capacity );
		if ( Kind < 2 ) AnimateFeeds( t );
		else
		{
			var show = t > .19f && t < .85f;
			if ( show && !_load.IsValid() )
				_load = Kind == 2
					? LocalPart( "Loading round", "models/satellite_support/ground/light_mortar/round.vmdl", LightMortar ? 1f : .89f )
					: LocalPart( "Loading round", "models/satellite_support/ordnance/shell.vmdl", RoundScale > 0f ? RoundScale : Flak ? .62f : .76f );
			if ( _load.IsValid() ) _load.Enabled = show;
			if ( show )
			{
				var breech = Kind == 3;
				var enter = Ramp( (t - .19f) / .33f );
				var ram = breech ? Ramp( (t - .54f) / .31f ) : MathX.Clamp( (t - .62f) / .19f, 0f, 1f );
				if ( !breech ) ram *= ram;
				var axis = Traverse.WorldRotation * Rotation.FromPitch( -_visualPitch );
				var start = Flak ? new Vector3( -69,-14,-8 ) : breech ? new Vector3( -59,-17,-9 ) : new Vector3( Muzzle.x + 13,14,9 );
				var aligned = Flak ? new Vector3( -53,0,0 ) : breech ? new Vector3( -45,0,0 ) : NextMuzzle() + Vector3.Forward * 6.1f;
				if ( breech )
				{
					aligned = axis.Inverse * (_breech.Port( WorldPosition + axis * EjectionPort ) - WorldPosition) + Vector3.Backward * 11f;
					start = aligned + new Vector3( -14f,-17f,-9f );
				}
				var at = aligned + Vector3.Forward * (ram * (breech ? 24f : -17f));
				_load.WorldPosition = WorldPosition + axis * Vector3.Lerp( start, at, enter );
				_load.WorldRotation = axis * Rotation.FromYaw( (1f - enter) * (breech ? 44f : -18f) );
			}
		}
		if ( Kind != 2 ) EjectCase();
		StepDrops();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _broken ) return;
		if ( ReadyAt > 0f && ReadyAt <= Time.Now ) { Rounds = Capacity; ReadyAt = 0f; }
		var user = Operator;
		if ( _last != user )
		{
			_last = user; _yawRate = _pitchRate = 0f; _pressed = _trigger = false;
			_desiredYaw = Heading; _desiredPitch = Elevation;
		}
		if ( !user.IsValid() || user.Health <= 0 || _lastInput > .24f ) return;
		AdvanceMount( Time.Delta );
		var shotRequested = (_pressed && Time.Now - _queuedAt < .2f) || (_trigger && Kind < 2);
		_pressed = false;
		if ( Time.Now < JammedUntil || !shotRequested || _shot > 0f || Rounds <= 0 || ReadyAt > 0f ) return;
		FireRound( user.GameObject );
	}

	private Vector3 NextMuzzle()
	{
		var offset = Kind == 2 && !LightMortar ? Muzzle + new Vector3( 0, -.22f, .69f ) : Muzzle;
		if ( Vierling )
		{
			var index = (Capacity - Rounds) % 4;
			offset.y *= IndexedSide( index );
			if ( index == 1 || index == 3 ) offset.z = 9.34f;
		}
		else if ( Twin && Rounds % 2 == 0 ) offset.y = -offset.y;
		return offset;
	}

	private float _dispersion;
	private Vector3 FireDirection()
	{
		if ( Kind != 0 || GrenadeLauncher ) return Axis.Forward;
		float pause = MathX.Clamp( Time.Now - FiredAt - ShotInterval, 0, 1 );
		_dispersion = MathX.Clamp( _dispersion - pause * 3f, 0f, 1f );
		// Area-uniform disk without relying on MathF in Breen.
		float radius = (.0021f + .0029f * _dispersion);
		_dispersion = MathX.Clamp( _dispersion + .105f, 0f, 1f );
		var offset = Vector3.Zero;
		for ( int i = 0; i < 6; i++ )
		{
			offset = new Vector3( Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ), 0 );
			if ( offset.LengthSquared <= 1f ) break;
			offset = Vector3.Zero;
		}
		offset *= radius;
		return (Axis.Forward + Axis.Right * offset.x + Axis.Up * offset.y).Normal;
	}

	private void FireRound( GameObject shooter )
	{
		var system = Scene.Get<SatelliteStrikeSystem>();
		if ( system is null ) return;
		var pivot = WorldPosition;
		var point = pivot + Axis * NextMuzzle();
		var check = Scene.Trace.Ray( pivot, point ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( shooter ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( check.StartedSolid || check.Hit ) return;
		var fired = Kind >= 2 || GrenadeLauncher ? system.GroundShell( GameObject, shooter, point, Axis.Forward, Kind == 2, Elevation )
			: system.AircraftFire( Kind, point, FireDirection(), Vector3.Zero, GameObject, shooter );
		if ( !fired ) return;
		// Preserve fractional tick time on continuous fire without banking idle time.
		var overdue = MathX.Clamp( (float)_shot, -Time.Delta, 0f );
		_shot = ShotInterval + (_trigger && Time.Now - FiredAt <= ShotInterval + Time.Delta ? overdue : 0f);
		FiredAt = Time.Now;

		Rounds--;
		if ( Rounds == 0 ) BeginReload();
	}

	public override void UpdatePlayerAnimator( PlayerController controller, SkinnedModelRenderer renderer )
	{
		base.UpdatePlayerAnimator( controller, renderer );
		if ( Twin || Vierling || !renderer.IsValid() || !SeatPosition.IsValid() ) return;
		renderer.Set( "sit", "not_sitting" );
		renderer.Set( "duck", GrenadeLauncher ? 1f : Browning ? .91f : 0f );
		renderer.WorldPosition = SeatPosition.WorldPosition;
		renderer.WorldRotation = SeatPosition.WorldRotation;
	}

	public override Transform CalculateEyeTransform( PlayerController player )
	{
		var yaw = _visualReady ? _visualYaw : Heading;
		var pitch = _visualReady ? _visualPitch : Elevation;
		var view = WorldRotation * new Angles( Kind == 2 ? 5f : -pitch, yaw, 0 ).ToRotation();
		var horizontal = WorldRotation * Rotation.FromYaw( yaw );
		// The rear aperture and post share this axis. Keep the eye far enough
		// back for both the Sandbox and editor near planes, including old spawns.
		var sight = Browning && (Sight - new Vector3( -25,0,6.07f )).LengthSquared < .001f
			? new Vector3( -30f,.007f,6.697f ) : Sight;
		var aim = (Kind == 2 ? horizontal : view) * sight;
		// Traverse carries the trunnion. The original ring and its eye point pitch about it.
		if ( ModelSight )
		{
			var eye = RingMount.WorldPosition + RingMount.WorldRotation * Sight;
			var restEye = RingMount.WorldPosition + RingMount.WorldRotation * new Vector3( -11, 1, 14 );
			return new Transform( Vector3.Lerp( restEye, eye, Ramp( _zoom ) ), RingMount.WorldRotation );
		}
		var rest = Flak ? aim + view * new Vector3( -16, 3, 5 )
			: GrenadeLauncher ? aim + view * new Vector3( -29, -2.6f, 4.1f )
			: Oerlikon ? view * new Vector3( -53, 0, 23 )
			: Vierling ? view * new Vector3( -64, 4, 43 )
			: Twin ? horizontal * new Vector3( -42f + pitch * .48f, 11f, 31f )
			: Kind == 3 ? view * new Vector3( -74, 26, 40 )
			: aim + (Kind == 2 ? horizontal : view) * new Vector3( -20, 0, 9 );
		var recoil = MathX.Clamp( 1f - (Time.Now - FiredAt) / (Kind >= 2 ? .33f : .115f), 0f, 1f );
		recoil *= recoil;
		// Move up to the physical eyepiece first. Its solid back is crossed under the shutter.
		var position = WorldPosition + Vector3.Lerp( rest, aim, _zoom );
		if ( HasOptics )
		{
			var ocular = Twin ? horizontal * new Vector3( -36f + pitch * .22f, 6f, 24f ) : (GrenadeLauncher ? view : horizontal) * Ocular;
			if ( _zoom < .59f )
				position = WorldPosition + Vector3.Lerp( rest, ocular, Ramp( _zoom / .59f ) );
			else
			{
				// Look along the optic past the front post. Keep the obstruction trace.
				var lens = GrenadeLauncher ? aim + view.Forward * 12f : aim;
				position = ClearView( WorldPosition, WorldPosition + lens, player.IsValid() ? player.GameObject : GameObject );
			}
		}
		var tilt = (recoil * (GrenadeLauncher ? .64f : Kind >= 2 ? .9f : .18f) + Impulse.Rock * .054f) * (1f - Ramp( _zoom ));
		return new Transform( position - view.Forward * (recoil * .5f),
			view * new Angles( -tilt, 0, 0 ).ToRotation() );
	}
	protected override void OnDisabled() { StopTraverse(); Release(); base.OnDisabled(); }
	protected override void OnDestroy() { StopTraverse(); Release(); base.OnDestroy(); }
}

internal sealed class SatelliteMountDrop
{
	internal GameObject Part;
	internal ModelRenderer Render;
	internal Vector3 Pos, Speed, Spin, Half, Scale, Offset, Normal;
	internal Rotation Rot, Rest;
	internal float Life, Birth, Radius;
	internal int Contacts;
	internal bool Box, Heavy, Sleep;
}
