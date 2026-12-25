
// The seat owns the sight and input. Only the host resolves a shot, from its
// configured mount, with the current occupant as attacker.
[Title( "ST Crew station" ), Icon( "gps_fixed" )]
public sealed class SatelliteCrewGun : Component, Local.IPlayerEvents
{
	[Sync( SyncFlags.FromHost )] public float JammedUntil { get; set; }
	[Property] public GameObject Vehicle { get; set; }
	[Property] public Vector3 Mount { get; set; }
	[Property] public float Arc { get; set; } = 38f;
	[Property] public bool Armor { get; set; }
	// Optional articulated roof mount. Existing aircraft and fixed stations share the original path.
	[Property] public GameObject RoofGun { get; set; }
	[Property] public int RoofType { get; set; }
	[Sync( SyncFlags.FromHost )] public float GunYaw { get; set; }
	[Sync( SyncFlags.FromHost )] public float GunPitch { get; set; }
	[Sync( SyncFlags.FromHost )] public int Rounds { get; set; } = 100;
	[Sync( SyncFlags.FromHost )] public float LoadedAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReportAt { get; set; } = -5f;
	private BaseChair _seat;
	private Player _local;
	private float _playedAt = -5f;
	private GameObject _display;
	private CrewGunSight _hud;
	private CameraComponent _filtered;
	private float _yaw, _pitch, _zoom, _azimuth, _altitude;
	private TimeUntil _send;
	private TimeSince _heard;
	private bool _trigger;
	private Player _gunner;
	// Keep the muzzle on the model. The remote lens is forward of the nose or above the turret.
	public Vector3 Lens
	{
		get
		{
			if ( Armor ) return Mount + Vector3.Up * 17f;
			if ( Arc > 50f ) return Mount.x > 210f ? new Vector3( 248, -17, -16 ) : new Vector3( 220, 0, -16 );
			return Mount + Vector3.Forward * 48f + Vector3.Up * 3f;
		}
	}
	private Vector3 Pivot => RoofGun.IsValid() ? RoofGun.WorldPosition : Vehicle.WorldPosition + Vehicle.WorldRotation * Mount;
	private Vector3 Outlet( Rotation rot ) => !RoofGun.IsValid() ? Pivot :
		Pivot + rot * (new Vector3( 39, 0, RoofType == 2 ? 2.4f : 2.77f ) * RoofGun.WorldScale.x);
	public Transform CurrentOptics() => Optics( _yaw, _pitch );
	public Transform Optics( float yaw, float pitch )
	{
		var rot = Axis( yaw, pitch );
		var eye = RoofGun.IsValid() ? Pivot + Vehicle.WorldRotation.Up * 16f : Vehicle.WorldPosition + Vehicle.WorldRotation * Lens;
		var ray = Scene.Trace.Sphere( 2f, Pivot, eye ).IgnoreGameObjectHierarchy( Vehicle ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( ray.Hit ) eye = ray.EndPosition + ray.Normal * 2f;
		var aim = Trace( rot );
		var delta = (aim.Hit ? aim.EndPosition : Pivot + rot.Forward * 8100f) - eye;
		if ( Vector3.Dot( delta, rot.Forward ) > 24f ) rot = Rotation.LookAt( delta, rot.Up );
		return new Transform( eye, rot );
	}
	private Rotation Axis( float yaw, float pitch ) => Vehicle.WorldRotation * Rotation.FromYaw( yaw ) * Rotation.FromPitch( -pitch );
	private Player Occupant()
	{
		if ( !_seat.IsValid() ) _seat = GetComponent<BaseChair>();
		if ( !_seat.IsValid() || !Vehicle.IsValid() ) return null;
		var pc = _seat is AircraftPassengerSeat seat ? seat.Rider() : _seat.GetOccupant();
		if ( !pc.IsValid() ) return null;
		return pc.GetComponent<Player>();
	}
	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying || !Vehicle.IsValid() ) return;
		var who = Occupant();
		if ( RoofGun.IsValid() )
		{
			// The cupola is carried around by the main turret. Stabilize the occupied gun in hull space.
			if ( who.IsValid() )
				RoofGun.WorldRotation = who == _local ? Axis( _yaw, _pitch ) : Axis( GunYaw, GunPitch );
			else RoofGun.LocalRotation = Rotation.Identity;
			float age = Time.Now - ReportAt;
			if ( age >= 0f && age < .09f )
				RoofGun.WorldRotation *= Rotation.FromPitch( -.65f * (1f - age / .09f) );
		}
		if ( ReportAt != _playedAt )
		{
			_playedAt = ReportAt;
			if ( Time.Now - ReportAt < .14f )
			{
				var pos = RoofGun.IsValid() ? Outlet( RoofGun.WorldRotation ) : Pivot;
				var sound = RoofType == 1 ? Sound.Play( "sounds/satellite_support/mount_m2.sound", pos ) :
					RoofType == 2 ? Sound.Play( "sounds/satellite_support/mount_heavy.sound", pos ) :
					SatelliteSpatialAudio.Play( "crew_auto", pos );
				SatelliteReportMix.Project( sound, pos, Scene, false );
			}
		}
		if ( _local is not null && (who != _local || !who.IsValid() || who.Health <= 0f) ) ClearView();
		if ( !who.IsValid() || !who.IsLocalPlayer || who.Health <= 0f ) return;
		if ( who != _local ) { _local = who; _yaw = _pitch = _zoom = 0f; _send = 0; }
		bool active = !Mouse.Visible && !Input.Suppressed;
		_zoom += ((active && Input.Down( "attack2" ) ? 1f : 0f) - _zoom) * (1f - MathX.ExponentialDecay( 1f, 0f, .08f, Time.Delta ));
		if ( active )
		{
			float normal = Armor ? AircraftPreferences.Get( 28 ) : 1f;
			float scoped = Armor ? AircraftPreferences.Get( 29 ) : 1f;
			float sensitivity = .125f * ((1f - _zoom) * normal + .38f * _zoom * scoped);
			_yaw -= Input.MouseDelta.x * sensitivity;
			_yaw = Arc >= 180f ? ((_yaw % 360f + 540f) % 360f - 180f) : MathX.Clamp( _yaw, -Arc, Arc );
			_pitch = MathX.Clamp( _pitch - Input.MouseDelta.y * sensitivity, Armor ? -15f : -52f, 38f );
		}
		if ( _send <= 0f || Input.Pressed( "attack1" ) || Input.Released( "attack1" ) )
		{
			Aim( _yaw, _pitch, active && (Input.Down( "attack1" ) || Input.Pressed( "attack1" )) );
			_send = .05f;
		}
	}
	[Rpc.Host( NetFlags.Unreliable )]
	private void Aim( float yaw, float pitch, bool trigger )
	{
		var who = Occupant();
		if ( !who.IsValid() || who.Health <= 0f || Rpc.Caller is null || who.Network.Owner != Rpc.Caller ||
			!float.IsFinite( yaw ) || !float.IsFinite( pitch ) ) return;
		_gunner = who;
		_azimuth = MathX.Clamp( yaw, -Arc, Arc );
		_altitude = MathX.Clamp( pitch, Armor ? -15f : -52f, 38f );
		if ( RoofGun.IsValid() ) { GunYaw = _azimuth; GunPitch = _altitude; }
		_trigger = trigger;
		_heard = 0;
	}
	private SceneTraceResult Trace( Rotation rot )
	{
		return Scene.Trace.Ray( Pivot, Pivot + rot.Forward * 8100f ).UseHitboxes()
			.IgnoreGameObjectHierarchy( Vehicle ).WithoutTags( "trigger", "satellite_fx" ).Run();
	}
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Vehicle.IsValid() ) return;
		if ( Rounds == 0 && Time.Now >= LoadedAt ) Rounds = 100;
		float interval = RoofType == 1 ? .116f : RoofType == 2 ? .103f : RoofType == 3 ? .075f : .098f;
		if ( Time.Now < JammedUntil || !_trigger || _heard > .19f || Rounds == 0 || Time.Now - ReportAt < interval ) return;
		var who = Occupant();
		if ( !who.IsValid() || who != _gunner || who.Health <= 0f ) { _trigger = false; return; }
		if ( _seat is AircraftPassengerSeat seat && (!seat.Aircraft.IsValid() || !seat.Aircraft.Damage.IsValid() ||
			seat.Aircraft.Damage.Destroyed || seat.Aircraft.Damage.Falling || seat.Aircraft.Damage.AbilityEfficiency <= .17f) ) return;
		var rot = Axis( _azimuth, _altitude );
		var trace = Trace( rot );
		if ( trace.StartedSolid ) return;
		ReportAt = Time.Now;
		Rounds--;
		if ( Rounds == 0 ) LoadedAt = Time.Now + 3.8f;
		var muzzle = Outlet( rot );
		if ( RoofGun.IsValid() )
		{
			if ( trace.Hit && trace.Distance < (muzzle - Pivot).Length ) muzzle = Pivot;
			AircraftEffects.Present( Scene, muzzle, SatelliteFx.Tracer, .055f, 16f, rot.Forward, silentAudio: true );
		}
		var range = trace.Hit ? (trace.EndPosition - muzzle).Length : 8100f;
		// Start the luminous streak beyond the optic's near field.
		if ( range > 85f ) AircraftEffects.Present( Scene, muzzle + rot.Forward * 78f, SatelliteFx.Tracer, .12f, range - 78f, rot.Forward, silentAudio: true );
		if ( !trace.Hit ) return;
		AircraftEffects.Present( Scene, trace.EndPosition + trace.Normal * 2f, SatelliteFx.TracerImpact, .4f, 9f, trace.Normal );
		var victim = trace.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( victim is null ) return;
		var info = new DamageInfo( RoofType == 1 ? 24f : RoofType == 2 ? 23f : 14f, who.GameObject, Vehicle ) { Origin = muzzle, Position = trace.EndPosition };
		info.Tags.Add( "bullet" );
		if ( _seat is AircraftPassengerSeat ) info.Tags.Add( "st_air_mg" );
		victim.OnDamage( info );
	}
	public void OnCameraPostSetup( CameraComponent camera )
	{
		if ( camera != Scene.Camera || !_local.IsValid() || Occupant() != _local ) return;
		if ( !camera.RenderExcludeTags.Has( "viewmodel" ) ) { camera.RenderExcludeTags.Add( "viewmodel" ); _filtered = camera; }
		var rot = Axis( _yaw, _pitch );
		var optics = Optics( _yaw, _pitch );
		camera.WorldRotation = optics.Rotation;
		camera.WorldPosition = optics.Position;
		var wide = Armor ? AircraftPreferences.Get( 26 ) : 74f;
		var close = Armor ? AircraftPreferences.Get( 27 ) : 34f;
		camera.FieldOfView = wide + (close - wide) * _zoom;
		if ( !_display.IsValid() )
		{
			_display = new GameObject( GameObject, true, "Gunner optics" );
			_display.NetworkMode = NetworkMode.Never;
			_display.Flags |= GameObjectFlags.NotSaved;
			_display.Components.Create<ScreenPanel>().ZIndex = 24;
		}
		_hud ??= _display.GetComponent<ScreenPanel>().GetPanel()?.AddChild<CrewGunSight>();
		_hud?.Refresh( Rounds, LoadedAt - Time.Now, Trace( rot ).Distance, Time.Now - ReportAt );
	}
	private void ClearView()
	{
		if ( _filtered.IsValid() ) _filtered.RenderExcludeTags.Remove( "viewmodel" );
		_filtered = null; _local = null;
		_display?.Destroy(); _display = null; _hud = null;
	}
	protected override void OnDisabled() { _trigger = false; ClearView(); }
	protected override void OnDestroy() { ClearView(); }
}

public sealed class CrewGunSight : Panel
{
	private readonly Label _state;
	private readonly Panel _dot;
	private TimeUntil _next;
	public CrewGunSight()
	{
		Style.PointerEvents = PointerEvents.None;
		Style.Position = PositionMode.Absolute;
		Style.Left = Style.Top = Length.Percent( 50f );
		_dot = Stroke( -1.5f,-1.5f,3,3 );
		for ( int i = -1; i <= 1; i += 2 )
		{
			Stroke( i * 22f - 9f, -1, 18, 2 );
			Stroke( i * 37f - 1f, -4, 2, 8 );
			Stroke( -1, i * 19f - 6, 2, 12 );
		}
		Stroke( -5,32,10,1 ); Stroke( -3,40,6,1 );
		_state = AddChild<Label>();
		_state.Style.Position = PositionMode.Absolute;
		_state.Style.Left = -115; _state.Style.Top = 58; _state.Style.Width = 230;
		_state.Style.TextAlign = TextAlign.Center;
		_state.Style.FontColor = new Color( .54f, 1f, .72f );
		_state.Style.FontFamily = "Roboto Mono"; _state.Style.FontSize = 13; _state.Style.FontWeight = 700;
		_state.Style.Set( "text-shadow", "0 1px 3px #001307" );
	}
	private Panel Stroke( float x, float y, float w, float h )
	{
		var m = AddChild<Panel>();
		m.Style.Position = PositionMode.Absolute;
		m.Style.Left = x; m.Style.Top = y; m.Style.Width = w; m.Style.Height = h;
		m.Style.BackgroundColor = new Color( .46f, 1f, .67f );
		m.Style.Set( "box-shadow", "0 0 2px #001407" );
		return m;
	}
	public void Refresh( int rounds, float wait, float distance, float age )
	{
		_dot.Style.BackgroundColor = age < .065f ? Color.White : new Color( .46f, 1f, .67f );
		if ( _next > 0f ) return;
		_next = .08f;
		var belt = rounds > 0 ? $"{rounds:000}" : $"RELOAD {MathX.Clamp( wait, 0f, 4f ):0.0}";
		_state.Text = $"MG   {belt}    {distance * .0254f:0} M";
	}
}
