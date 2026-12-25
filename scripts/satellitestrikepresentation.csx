using Sandbox;
using System;

public enum SatelliteFx
{
	Shell,
	Rocket,
	Tracer,
	Bomb,
	Canister,
	Helicopter,
	Bomber,
	ShellImpact,
	RocketImpact,
	BombImpact,
	Cloud,
	TracerImpact,
	ShellLaunch,
	RocketLaunch,
	CanisterLaunch,
	ScreenSmoke,
	AircraftGunReport,
	AircraftCannonReport,
	AircraftTracer
}

public sealed class SatelliteBlastLook
{
	public float Duration;
	public float Wave;
	public float WaveTime;
	public float Dust;
	public float Loft;
	public float Shake;
	public float Heat;
	public int Embers;

	public static SatelliteBlastLook For( SatelliteFx effect )
	{
		switch ( effect )
		{
			case SatelliteFx.ShellImpact:
				return new SatelliteBlastLook { Duration = 30f,
					Wave = 8.6f, WaveTime = 0.54f, Dust = 2.1f, Loft = 1.66f, Shake = 15f, Heat = 0.86f, Embers = 10 };
			case SatelliteFx.RocketImpact:
				return new SatelliteBlastLook { Duration = 28f,
					Wave = 7.6f, WaveTime = 0.48f, Dust = 1.9f, Loft = 1.96f, Shake = 17f, Heat = 1.04f, Embers = 11 };
			case SatelliteFx.BombImpact:
				return new SatelliteBlastLook { Duration = BombDuration(),
					Wave = 12.5f, WaveTime = 0.73f, Dust = 3.0f, Loft = 3.1f, Shake = 32f, Heat = 1.22f, Embers = 12 };
			default:
				return new SatelliteBlastLook { Duration = 0.92f, Dust = 0.8f, Loft = 0.5f, Heat = 0.68f, Embers = 4 };
		}
	}

	private static float BombDuration()
	{
		var scene = Game.ActiveScene;
		if ( scene is null ) return 45f;
		return SatelliteSettingsPage.ReadSmokeDuration();
	}

	public static float FrontScale( float phase )
	{
		var left = 1f - MathX.Clamp( phase, 0f, 1f );
		return 0.10f + 0.90f * (1f - left * left * left);
	}

	public static float ShockStrength( float distance, float range )
	{
		var proximity = MathX.Clamp( 1f - distance / range, 0f, 1f );
		return proximity * (0.65f + proximity * 0.35f);
	}

	internal float SurfaceFlashAt( float age, bool heavy )
	{
		var peak = 1f - MathX.Clamp( age / 0.070f, 0f, 1f );
		var spill = 1f - MathX.Clamp( age / (heavy ? 0.24f : 0.17f), 0f, 1f );
		return Heat * ((heavy ? 15f : 10f) * peak * peak + 3.5f * spill * spill);
	}
}

public sealed class SatelliteStrikePresentation : Component
{
	[Property] public int Effect { get; set; }
	// Zero preserves the existing tablet and aircraft presentation.
	[Property] public int MountFx { get; set; } // 1 heavy MG, 2 twin AA, 3 mortar, 4 field, 5 light mortar, 6 M2, 7 Flak 88, 8 AGS-17
	private ModelRenderer _muzzleGas, _sideGas, _flashWing;
	private bool IsFieldGun => MountFx == 4 || MountFx == 7;
	private bool IsMine => MountFx == 3 || MountFx == 5;
	[Property] public float Duration { get; set; } = 1f;
	[Property] public float Size { get; set; }
	[Property] public float StartedAt { get; set; }
	[Property] public Vector3 SurfaceNormal { get; set; } = Vector3.Up;
	[Property] public bool AirBurst { get; set; }
	[Property] public bool AirframeBreakup { get; set; }
	[Property] public Vector3 BreakupVelocity { get; set; }
	[Property] public bool BulletDust { get; set; }
	[Property] public bool FullVolume { get; set; } = true;
	[Property] public bool HideCanister { get; set; }
	[Property] public int VisualSeed { get; set; }
	[Property] public string AudioOverride { get; set; }
	[Property] public bool SilentAudio { get; set; }
	[Property] public string SustainAudio { get; set; }
	[Property] public bool SupportFollowUp { get; set; }
	[Property] public float ContactSeconds { get; set; }
	private float FlightEnd => ContactSeconds > 0f ? ContactSeconds : Duration;
	[Property] public bool ImmediateFlightAudio { get; set; }
	[Property] public bool BombReleaseAudio { get; set; }
	[Property] public bool PreviewOnly { get; set; }
	[Property] public int PreviewVariant { get; set; } = -1;
	[Property] public int PreviewLayers { get; set; } = 7;

	private const int AirframePartLimit = 24;
	private const int ImpactAudioLimit = 12;
	private const float SustainAudioRange = 3600f;
	private const int ShrapnelCount = 34;
	private ModelRenderer _mist;
	private ModelRenderer[] _embers;
	private ModelRenderer[] _shrapnel;
	private ModelRenderer[] _shrapnelTrails;
	private Vector3[] _shrapnelDirections;
	private Vector3 _shrapnelRight;
	private Vector3 _shrapnelForward;
	private Vector3 _shrapnelGravity = Vector3.Down;
	private ModelRenderer[] _airframe;
	private Color[] _airframeTint;
	private int _airframeParts;
	private float _airframeVisibility = -1f;
	private SatelliteSmokeTrail _trail;
	private Vector3 _trailAnchor;
	private bool _hasTrailAnchor;
	private ModelRenderer _glow;
	private ModelRenderer _beacon;
	private SatelliteAttackProfile _gunProfile;
	private int _nextGunShot;
	private SatelliteBlastLook _blast;
	private ModelRenderer _pressureWave;
	private bool _usesProjectedWave;
	private bool _shakePending;
	private PointLight _blastLight;
	private SoundHandle _sound;
	private float _soundVolume;
	private string _soundKey;
	private SoundHandle _sustainAudio;
	private string _sustainKey;
	private float _sustainVolume;
	private float _nextSustainAt;
	private SoundHandle _impactTransient;
	private SoundHandle _debrisAudio;
	private SoundHandle _distantAudio;
	private SoundHandle _cloudAudio;
	private TimeSince _age;
	private bool _flightReportPending;
	private ModelRenderer _projectileBody;
	private GameObject _canisterLid;
	private ModelRenderer _searchLamp;
	private GameObject _blastDetails;
	private int _detailQuality = -1;
	private int _mistQuality = -1;
	private GameObject _cheapMist;

	private SatelliteFx Kind => (SatelliteFx)Effect;
	private bool IsBlastImpact => Kind is SatelliteFx.ShellImpact or SatelliteFx.RocketImpact or SatelliteFx.BombImpact;
	private bool IsImpact => IsBlastImpact || Kind == SatelliteFx.TracerImpact;
	private bool IsTracer => Kind is SatelliteFx.Tracer or SatelliteFx.AircraftTracer;
	private bool IsLaunch => Kind is SatelliteFx.ShellLaunch or SatelliteFx.RocketLaunch or SatelliteFx.CanisterLaunch or SatelliteFx.AircraftGunReport or SatelliteFx.AircraftCannonReport;
	private bool IsAircraft => Kind is SatelliteFx.Helicopter or SatelliteFx.Bomber;
	private bool IsPowered => Kind is SatelliteFx.Rocket or SatelliteFx.Canister;
	private bool HasTrail => Kind is SatelliteFx.Shell or SatelliteFx.Rocket or SatelliteFx.Bomb or SatelliteFx.Canister or SatelliteFx.Bomber;
	// Length of the terminal approach recording, in seconds at its authored pitch.
	private float WhistleSeconds => Kind switch
	{
		SatelliteFx.Shell => 1.82f, SatelliteFx.Rocket => 1.65f,
		SatelliteFx.Canister => 1.85f, SatelliteFx.Bomb => 2.55f, _ => 0f
	};

	protected override void OnStart()
	{
		var age = StartedAt > 0f ? MathX.Clamp( Time.Now - StartedAt, 0f, Duration ) : 0f;
		_age = age;
		if ( Duration <= 0f || age >= Duration ) return;
		if ( IsTracer )
		{
			if ( Size > 0f ) _glow = SatelliteFxMesh.AddGlow( LocalEffect( "Tracer geometry" ) );
			UpdateTracer( age );
			return;
		}
		if ( IsAircraft )
		{
			UpdateAirframeVisibility( age );
			_beacon = SatelliteFxMesh.AddGlow( LocalEffect( "Airframe beacon" ) );
			if ( _beacon.IsValid() )
			{
				_beacon.Enabled = false;
				_beacon.LocalPosition = Kind == SatelliteFx.Bomber ? new Vector3( -70, 0, 28 ) : new Vector3( -65, 0, 27 );
			}
		}
		StartWorldAudio( age );
		if ( MountFx > 0 && IsLaunch )
		{
			_glow = GasVolume( 3 );
			if ( IsFieldGun || MountFx == 1 || MountFx == 6 ) _flashWing = GasVolume( 2 );
			if ( SatelliteVfxSettings.GetQuality() >= 2 && Scene.Camera.IsValid() &&
				(Scene.Camera.WorldPosition - WorldPosition).Length < (MountFx >= 3 ? 11000f : 4000f) )
			{
				_muzzleGas = GasVolume( 0 );
				if ( IsFieldGun ) _sideGas = GasVolume( 1 );
			}
			UpdateMountFlash( age );
		}
		if ( IsFieldGun && Kind == SatelliteFx.Shell )
			_glow = SatelliteFxMesh.AddGlow( LocalEffect( "Shell base tracer" ) );
		if ( (MountFx == 2 || MountFx == 8) && Kind == SatelliteFx.TracerImpact )
			_glow = GasVolume( 5 );
		if ( Kind is SatelliteFx.AircraftGunReport or SatelliteFx.AircraftCannonReport )
		{
			if ( MountFx == 0 ) _glow = SatelliteFxMesh.AddGlow( LocalEffect( "Aircraft weapon muzzle flash" ) );
			return;
		}
		if ( HasTrail && !IsAircraft ) _projectileBody = GetComponentInChildren<ModelRenderer>( true );
		if ( Kind is SatelliteFx.ScreenSmoke or SatelliteFx.TracerImpact )
			UpdateMistQuality( age );
		if ( IsPowered ) _glow = SatelliteFxMesh.AddGlow( LocalEffect( "Exhaust glow" ) );
		if ( Kind == SatelliteFx.Cloud && !HideCanister )
		{
			var body = LocalEffect( "Embedded canister" );
			body.LocalRotation = Rotation.LookAt( SurfaceNormal ) * Rotation.FromPitch( -9f );
			body.LocalPosition = -SurfaceNormal * 5f;
			body.AddComponent<ModelRenderer>().Model = Model.Load( "models/satellite_support/field/canister.vmdl" );
			_canisterLid = new GameObject( body, true, "Sliding vent collar" );
			_canisterLid.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_canisterLid.AddComponent<ModelRenderer>().Model = Model.Load( "models/satellite_support/field/collar.vmdl" );
		}
		if ( Kind == SatelliteFx.Cloud )
		{
			var vent = LocalEffect( "Gas from canister vent" ).Components.Create<SatelliteGasVent>( true );
			var normal = SurfaceNormal.LengthSquared > 0.5f ? SurfaceNormal.Normal : Vector3.Up;
			var source = _canisterLid.IsValid() ? _canisterLid.Parent.WorldPosition + _canisterLid.Parent.WorldRotation.Forward * 10f : WorldPosition + normal * 5f;
			var layers = (PreviewLayers & 1) != 0 ? 1 : 0;
			if ( (PreviewLayers & 4) != 0 ) layers |= 2;
			if ( (PreviewLayers & 2) != 0 ) layers |= 4;
			vent.Configure( VisualSeed, source, normal, Size, Duration, age, !HideCanister, PreviewVariant, layers );
		}
		if ( Kind == SatelliteFx.Helicopter )
		{
			_glow = SatelliteFxMesh.AddGlow( LocalEffect( "Minigun muzzle" ) );
			_gunProfile = SatelliteAttackProfile.For( SatelliteCall.Helicopter );
			_searchLamp = SatelliteFxMesh.AddGlow( LocalEffect( "Chin searchlight" ) );
			_searchLamp.LocalPosition = new Vector3( 112f, 9f, -28f );
		}
		if ( !IsImpact ) return;
		try
		{
			_blast = SatelliteBlastLook.For( Kind );
			if ( MountFx == 2 ) _blast.Embers = 7;
			if ( MountFx == 8 ) _blast.Embers = 6;
			if ( IsMine )
			{
				_blast.Shake *= MountFx == 5 ? .37f : .63f;
				_blast.Loft *= 1.24f;
				_blast.Dust *= .74f;
				_blast.Embers = MountFx == 5 ? 3 : 6;
			}
			CreateBlast( age );
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support could not initialize the blast layers for {Kind}: {exception.Message}" );
		}
	}

	private void UpdateAirframeVisibility( float age )
	{
		if ( _airframe is null )
		{
			_airframe = new ModelRenderer[AirframePartLimit];
			_airframeTint = new Color[AirframePartLimit];
		}
		if ( _airframeParts == 0 )
		{
			foreach ( var renderer in GameObject.GetComponentsInChildren<ModelRenderer>( true, true ) )
			{
				if ( _airframeParts >= AirframePartLimit ) break;
				_airframe[_airframeParts] = renderer;
				_airframeTint[_airframeParts] = renderer.Tint;
				_airframeParts++;
			}
		}
		var visibility = SatelliteFlyover.VisibilityAt( age, Duration );
		if ( _airframeParts == 0 || visibility == _airframeVisibility ) return;
		_airframeVisibility = visibility;
		for ( var i = 0; i < _airframeParts; i++ )
		{
			var renderer = _airframe[i];
			if ( !renderer.IsValid() ) continue;
			var tint = _airframeTint[i];
			renderer.Tint = new Color( tint.r, tint.g, tint.b, visibility * tint.a );
			renderer.Enabled = visibility > 0.008f;
		}
	}

	private void CreateBlast( float age )
	{
		_shakePending = _blast.Wave > 0f && !PreviewOnly && age < 1.10f;
		if ( _shakePending ) Scene.Get<SatelliteMapSystem>()?.RegisterBlastShock( WorldPosition, StartedAt > 0f ? StartedAt : Time.Now, Size * (_blast.Wave + 9f), _blast.Shake * 1.1f );
		UpdateBlastQuality( age );
		if ( !IsBlastImpact ) return;
		if ( Kind == SatelliteFx.ShellImpact && !AirBurst )
		{
			if ( age > 2f ) return;
			var quality = SatelliteVfxSettings.GetQuality();
			_soil = new ModelRenderer[quality < 2 ? 3 : quality == 2 ? 6 : 9];
			for ( int i = 0; i < _soil.Length; ++i )
			{
				var puff = SatelliteFxMesh.AddAirDust( LocalEffect( "Impact soil" ) );
				if ( !puff.IsValid() ) continue;
				puff.Attributes.Set( "PlumeSeed", WorldPosition + new Vector3( 21, 33, 17 ) * i );
				_soil[i] = puff;
			}
			UpdateSoil( age );
			return;
		}
		if ( AirframeBreakup && age < WreckLife )
		{
			// Ground crashes keep the ground Pyro pass. In flight there is no dust skirt.
			int quality = SatelliteVfxSettings.GetQuality();
			int count = quality < 2 ? 3 : quality == 2 ? 7 : 10;
			_wreckCloud = new ModelRenderer[count];
			for ( int i = 0; i < count; ++i )
			{
				var puff = SatelliteFxMesh.AddAirDust( LocalEffect( "Burning fuel" ) );
				if ( !puff.IsValid() ) continue;
				puff.Attributes.Set( "PlumeSeed", WorldPosition + new Vector3( 47f, 19f, 73f ) * i );
				_wreckCloud[i] = puff;
			}
			UpdateWreck( age );
		}
		if ( AirframeBreakup && AirBurst ) return;
		if ( AirBurst )
		{
			// Air impacts have no supporting surface for a ground ring or a dust skirt.
			if ( age >= AirDustLifetime ) return;
			_airPuffs = new ModelRenderer[SatelliteVfxSettings.GetQuality() >= 2 ? 7 : 3];
			for ( int i = 0; i < _airPuffs.Length; ++i )
			{
				var puff = SatelliteFxMesh.AddAirDust( LocalEffect( "Dispersing impact dust" ) );
				if ( !puff.IsValid() ) continue;
				puff.Attributes.Set( "PlumeSeed", WorldPosition + Vector3.Forward * (i * 19f) );
				_airPuffs[i] = puff;
			}
			UpdateAirBurst( age );
			return;
		}
		var cloud = LocalEffect( "Pyro impact" ).Components.Create<SatellitePyroImpact>( true );
		var pyroLayers = (PreviewLayers & 1) | (PreviewLayers & 2) | (PreviewLayers & 4);
		cloud.Configure( SurfaceNormal, Size, Duration, FullVolume, Kind, age, PreviewVariant, VisualSeed, pyroLayers );
	}

	private const float WreckLife = 5.2f;
	private ModelRenderer[] _wreckCloud;
	private void UpdateWreck( float age )
	{
		// All timers use the network event age so late observers see the same phase.
		var carry = AirBurst ? BreakupVelocity : Vector3.Zero;
		for ( int i = 0; i < _wreckCloud.Length; ++i )
		{
			var puff = _wreckCloud[i];
			if ( !puff.IsValid() ) continue;
			var core = i == 0;
			float delay = core ? 0f : .024f * ((i * 3) % 8);
			float local = age - delay;
			float life = WreckLife - .38f * (i % 5);
			if ( age >= life ) { puff.GameObject.Destroy(); continue; }
			puff.Enabled = local >= 0f;
			if ( !puff.Enabled ) continue;
			float roll = local / (.21f + local);
			float t = local / (life - delay);
			float yaw = i * 137.51f + WorldPosition.x + local * 9f;
			var radial = Rotation.FromYaw( yaw ).Forward;
			var lift = Vector3.Up * (AirBurst ? .24f * (i % 5 - 2) : .22f);
			var offset = core ? Vector3.Zero : (radial + lift) * Size * (1.1f + .27f * (i % 4)) * roll;
			var center = WorldPosition + offset + carry * ((.055f + .023f * (i % 4)) * roll)
				+ Vector3.Up * Size * (t * (2.1f + .36f * (i % 4)) + (AirBurst ? 0f : .36f))
				+ new Vector3( 19f, 7f, 0f ) * local;
			float radius = Size * ((core ? .63f : .18f) + roll * (core ? 1.48f : 1.04f) + t * .74f);
			float heat = MathX.Clamp( (core ? 1.13f : .94f) - local / (core ? .61f : .59f + .16f * (i % 4)), 0f, 1.13f );
			float density = (core ? 3.6f : 2.45f) * (1f - t) * (1f - t);
			if ( !core ) density *= MathX.Clamp( local * 17f, 0f, 1f );
			puff.Attributes.Set( "PlumeAge", roll * 1.82f + local * .67f );
			puff.Attributes.Set( "WreckHeat", heat );
			SatelliteFxMesh.Smoke( puff, center, new Vector3( radius, radius, radius * (.86f + t * .49f) ),
				new Vector3( .063f, .054f, .05f ) + Vector3.One * (.15f * t + .012f * (i % 4)), density );
		}
		if ( age >= WreckLife ) _wreckCloud = null;
	}

	private ModelRenderer[] _airPuffs;
	private bool IsMissileBurst => Kind is SatelliteFx.ShellImpact or SatelliteFx.RocketImpact;
	private float AirDustLifetime => IsMine ? (MountFx == 5 ? 2.8f : 3.8f) : IsMissileBurst ? 6f : 1.65f;

	private void UpdateAirBurst( float age )
	{
		if ( _airPuffs is null ) return;
		var field = IsFieldGun;
		var flash = 1f - MathX.Clamp( age / (IsMine ? .098f : field ? .15f : .19f), 0f, 1f );
		// Light the rolling dust itself so the flash shares its irregular silhouette.
		var heat = new Vector3( 5.2f, 1.65f, .32f ) * (flash * flash);
		var missile = Kind == SatelliteFx.RocketImpact;
		// The initial expansion is fast even when the smoke takes several seconds to disperse.
		var expansion = age / (age + (IsMine ? .028f : .24f));
		var drift = Vector3.Up * (age * 13f) + new Vector3( 14f, 6f, 0f ) * age;
		var scale = IsMine ? Size * .84f : missile ? MathX.Clamp( Size * 1.7f, 40f, 86f ) : Size;
		for ( int i = 0; i < _airPuffs.Length; ++i )
		{
			var puff = _airPuffs[i];
			if ( !puff.IsValid() ) continue;
			var core = i == 0;
			var lifetime = missile ? AirDustLifetime - .35f * (i % 4) : 1.13f + .17f * (i % 4);
			var t = MathX.Clamp( age / lifetime, 0f, 1f );
			if ( t >= 1f ) { puff.GameObject.Destroy(); continue; }
			var spread = IsMine ? expansion * .56f : missile ? expansion + .33f * t : t * (2f - t);
			var dir = Rotation.From( (i % 3 - 1) * 38f, 137.51f * i + WorldPosition.x, 0f ).Forward;
			var reach = missile ? 1.85f + i * .16f : 2.6f + i * .26f;
			var offset = dir * (core ? 0f : scale * reach * spread);
			if ( IsMine ) offset = new Vector3( offset.x, offset.y, offset.z * 1.48f ) + Vector3.Up * (scale * spread * (1f - t * t));
			else if ( field ) offset *= 1.24f;
			var center = WorldPosition + offset + (IsMine ? Vector3.Down * (scale * .26f * t * t) : missile ? drift : Vector3.Up * (Size * t * 1.25f) + Vector3.Left * (t * 42f));
			var radius = scale * (.43f + 2f * spread) * (core ? 1.4f : 1f);
			var density = 1.9f * (1f - t) * (1f - t);
			var shade = new Vector3( .41f, .39f, .36f ) + Vector3.One * (.035f * (i % 3));
			if ( missile )
			{
				// Keep the centre opaque first, then let the thinner outer billows break up.
				var fade = 1f - t * t;
				density = (core ? 4.6f : 2.65f) * fade * fade * (1f - .65f * t);
				shade *= (core ? .47f : .65f) + .36f * t;
			}
			puff.WorldRotation = Rotation.Identity;
			puff.Attributes.Set( "PlumeAge", missile ? .6f * expansion + .32f * age : age );
			SatelliteFxMesh.Smoke( puff, center, new Vector3( radius, radius, radius * .92f ),
				shade + heat * (core ? 1f : field || IsMine ? .12f : .45f), density );
		}
		if ( age >= AirDustLifetime ) _airPuffs = null;
	}

	private void UpdateMistQuality( float age )
	{
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality == _mistQuality ) return;
		_mistQuality = quality;
		if ( _mist.IsValid() ) { _mist.Enabled = false; _mist.GameObject.Destroy(); }
		_mist = null;
		if ( _cheapMist.IsValid() ) { _cheapMist.Enabled = false; _cheapMist.Destroy(); }
		_cheapMist = null;
		if ( age >= Duration ) return;
		if ( quality >= 2 || MountFx > 0 )
		{
			_mist = MountFx == 8 ? SatelliteFxMesh.AddAirDust( LocalEffect( "Drifting residue" ) ) : SatelliteFxMesh.AddSmoke( LocalEffect( "Turbulent mist" ) );
			// The volume shader samples in world axes. A rotated parent must not
			// turn the short Z extent into a vertical clipping plane.
			if ( !_mist.IsValid() ) return;
			if ( Kind == SatelliteFx.ScreenSmoke || MountFx == 8 ) _mist.WorldRotation = Rotation.Identity;
			_mist.Attributes.Set( "PlumeMode", Kind == SatelliteFx.ScreenSmoke ? 2f : BulletDust ? -1f : 0f );
			_mist.Attributes.Set( "PlumeSeed", WorldPosition );
			return;
		}
		_cheapMist = LocalEffect( "Basic smoke cards" );
		if ( Kind == SatelliteFx.ScreenSmoke )
			_cheapMist.Components.Create<SatelliteGasVent>( true ).Configure( VisualSeed, WorldPosition, SurfaceNormal, Size, Duration, age, false, PreviewVariant, 7, true );
		else
			_cheapMist.Components.Create<SatellitePyroImpact>( true ).Configure( SurfaceNormal, Size * (BulletDust ? .22f : .12f), Duration, true, SatelliteFx.ShellImpact, age, PreviewVariant, VisualSeed, 5 );
	}

	private void UpdateBlastQuality( float age )
	{
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality == _detailQuality ) return;
		_detailQuality = quality;
		if ( _blastDetails.IsValid() )
		{
			_blastDetails.Enabled = false;
			_blastDetails.Destroy();
		}
		_blastDetails = null;
		_grit = null;
		_earth = null;
		_embers = null;
		_shrapnel = null;
		_shrapnelTrails = null;
		_blastLight = null;
		_pressureWave = null;
		// Skip component construction too: rubble precomputes hundreds of
		// collision sweeps before it ever becomes visible.
		if ( quality < 2 || age >= Duration ) return;
		_blastDetails = LocalEffect( "Blast detail layers" );
		CreateBlastDetails( age );
	}

	private GameObject BlastEffect( string name )
	{
		var visual = new GameObject( _blastDetails, true, name );
		visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		visual.Tags.Add( "satellite_fx" );
		return visual;
	}

	private ModelRenderer[] _grit;
	private ModelRenderer[] _earth;

	// Local ballistic flecks. Limit detail to nearby hits and the lifetime of the parent effect.
	private void CreateGroundKick( float age )
	{
		if ( age > .68f || !Scene.Camera.IsValid() || (Scene.Camera.WorldPosition - WorldPosition).LengthSquared > 4800f * 4800f ) return;
		_earth = new ModelRenderer[_detailQuality == 2 ? 3 : 5];
		for ( int i = 0; i < _earth.Length; ++i )
		{
			var puff = SatelliteFxMesh.AddAirDust( BlastEffect( "Ground spray" ) );
			if ( !puff.IsValid() ) continue;
			puff.WorldRotation = Rotation.Identity;
			puff.Attributes.Set( "PlumeSeed", WorldPosition + Vector3.Up * (72f + i * 57f) );
			_earth[i] = puff;
		}
		var model = Model.Load( "models/satellite_support/fx/impact_rubble.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		_grit = new ModelRenderer[_detailQuality == 2 ? 8 : 15];
		for ( var i = 0; i < _grit.Length; i++ )
		{
			var chip = BlastEffect( "Thrown earth" ).Components.Create<ModelRenderer>( true );
			chip.Model = model;
			chip.Tint = new Color( .23f, .16f, .105f );
			_grit[i] = chip;
		}
	}

	private void UpdateGroundKick( float age )
	{
		if ( _earth is not null )
		{
			for ( int i = 0; i < _earth.Length; i++ )
			{
				var puff = _earth[i];
				if ( !puff.IsValid() ) continue;
				var phase = MathX.Clamp( age / (.46f + i * .062f), 0f, 1f );
				if ( phase >= 1f ) { puff.GameObject.Destroy(); continue; }
				var u = 1f - MathX.Clamp( age / .17f, 0f, 1f );
				var rise = 1f - u * u * u;
				var height = rise * (1f - phase * phase) * (i == 0 ? 13f : 20f + (i % 3) * 10f);
				var axis = Rotation.FromYaw( WorldPosition.y + 137.5f * i ).Forward;
				var at = WorldPosition + SurfaceNormal * height + axis * (i == 0 ? 0f : rise * (10f + 32f * phase));
				var w = i == 0 ? 12f + rise * 38f : 5f + 9f * rise + 14f * phase;
				var z = i == 0 ? 14f : 6f + height * 1.22f;
				puff.Attributes.Set( "PlumeAge", age * 3.4f );
				SatelliteFxMesh.Smoke( puff, at, new Vector3( w,w,z ), new Vector3( .28f,.185f,.117f ), 3.8f * (1f - phase) * (1f - phase) );
			}
			if ( age > .73f ) _earth = null;
		}
		if ( _grit is null ) return;
		if ( age >= .81f ) { foreach ( var chip in _grit ) if ( chip.IsValid() ) chip.Enabled = false; _grit = null; return; }
		for ( var i = 0; i < _grit.Length; i++ )
		{
			var bit = _grit[i];
			if ( !bit.IsValid() ) continue;
			var lift = 156f + i % 6 * 35f;
			var h = age * (lift - 435f * age);
			bit.Enabled = h >= 0f;
			if ( !bit.Enabled ) continue;
			var radial = Rotation.FromYaw( WorldPosition.x + 137.5f * i ).Forward;
			var tangent = radial - SurfaceNormal * Vector3.Dot( radial, SurfaceNormal );
			bit.WorldPosition = WorldPosition + SurfaceNormal * h + tangent * (age * (61f + i % 5 * 32f));
			bit.WorldRotation = new Angles( 59f * i + age * 480f, 110f * i, age * 600f ).ToRotation();
			bit.LocalScale = new Vector3( 1f, 1.5f, 2.3f ) * ((.39f + .25f * (i % 4)) * MathX.Clamp( h / 5f, .04f, 1f ));
		}
	}

	private void CreateBlastDetails( float age )
	{
		if ( !AirBurst && MountFx == 8 && (PreviewLayers & 2) != 0 ) CreateGroundKick( age );
		if ( (!AirBurst || AirframeBreakup) && _blast.Wave > 0f )
		{
			if ( (PreviewLayers & 2) != 0 && (FullVolume || AirframeBreakup) && age < 0.24f && FlashAvailable() )
			{
				var glow = BlastEffect( "Blast illumination" );
				glow.WorldPosition = WorldPosition + SurfaceNormal * (Size * 0.78f);
				_blastLight = glow.Components.Create<PointLight>( true );
				_blastLight.Shadows = false;
				_blastLight.FogStrength = 0f;
				_blastLight.Radius = Size * (Kind == SatelliteFx.BombImpact ? 4.1f : 3.5f);
				UpdateSurfaceFlash( age );
			}
		}
		if ( !AirBurst && _blast.Wave > 0f )
		{
			if ( (PreviewLayers & 2) != 0 && age < _blast.WaveTime ) CreatePressureWave( Model.Load( "models/satellite_support/fx/blast_volume.vmdl" ), age );
			if ( (PreviewLayers & 4) != 0 && age < 11f )
			{
				var debrisObject = BlastEffect( "Impact debris" );
				var debris = debrisObject.Components.Create<SatelliteImpactDebris>( true );
				debris.Configure( SurfaceNormal, Size, Kind, FullVolume, age );
				// Pyro supplies the persistent plume and ground dust. Only the rubble needs separate trails.
				if ( Kind == SatelliteFx.BombImpact && age < SatelliteBombDust.TrailDuration )
				{
					var dust = BlastEffect( "Bomb dust" ).Components.Create<SatelliteBombDust>( true );
					dust.Configure( SurfaceNormal, Size, Duration, FullVolume, age, debris );
				}
			}
		}
		if ( !AirBurst && (PreviewLayers & 2) != 0 && age < 2f && _blast.Embers > 0 )
		{
			_embers = new ModelRenderer[_detailQuality == 2 ? _blast.Embers / 2 : _blast.Embers];
			for ( var i = 0; i < _embers.Length; i++ )
				_embers[i] = SatelliteFxMesh.AddGlow( BlastEffect( "Hot fragment" ) );
		}
		if ( (PreviewLayers & 4) != 0 && Kind == SatelliteFx.BombImpact && (FullVolume || AirframeBreakup) && age < 1.65f ) CreateShrapnel( age );
		UpdateEmbers( age );
	}

	private void CreateShrapnel( float age )
	{
		var normal = SurfaceNormal.LengthSquared > 0.5f ? SurfaceNormal.Normal : Vector3.Up;
		var reference = normal.z * normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
		_shrapnelRight = Vector3.Cross( normal, reference ).Normal;
		_shrapnelForward = Vector3.Cross( normal, _shrapnelRight ).Normal;
		var gravity = Scene.PhysicsWorld.Gravity;
		_shrapnelGravity = gravity.LengthSquared > 1f ? gravity.Normal : Vector3.Down;
		var count = _detailQuality == 2 ? 12 : ShrapnelCount;
		_shrapnel = new ModelRenderer[count];
		_shrapnelTrails = new ModelRenderer[count];
		_shrapnelDirections = new Vector3[count];
		for ( var i = 0; i < count; i++ )
		{
			var angle = i * 137.50776f + WorldPosition.x * 0.31f + WorldPosition.y * 0.17f;
			var radial = Rotation.FromYaw( angle ).Forward;
			var lateral = _shrapnelRight * radial.x + _shrapnelForward * radial.y;
			var lift = 0.17f + (i % 7) * 0.088f;
			if ( AirframeBreakup && AirBurst ) lift = (i % 7 - 3) * .27f;
			_shrapnelDirections[i] = (lateral * (1f - (lift < 0f ? -lift : lift) * 0.35f) + normal * lift).Normal;
			_shrapnel[i] = SatelliteFxMesh.AddGlow( BlastEffect( "Bomb casing fragment" ) );
			if ( _detailQuality == 3 ) _shrapnelTrails[i] = SatelliteFxMesh.AddSmoke( BlastEffect( "Shrapnel smoke trail" ) );
		}
		UpdateShrapnel( age );
	}

	private void UpdateShrapnel( float age )
	{
		if ( _shrapnel is null ) return;
		var elapsed = age;
		var fade = 1f - MathX.Clamp( elapsed / 1.65f, 0f, 1f );
		var origin = WorldPosition + SurfaceNormal * 18f;
		for ( var i = 0; i < _shrapnel.Length; i++ )
		{
			var fragment = _shrapnel[i];
			if ( !fragment.IsValid() ) continue;
			if ( fade <= 0f )
			{
				fragment.GameObject.Destroy();
				if ( _shrapnelTrails[i].IsValid() ) _shrapnelTrails[i].GameObject.Destroy();
				continue;
			}
			fragment.Enabled = true;
			var speed = Size * (3.2f + (i % 6) * 0.58f);
			var time = elapsed * (0.72f + (i % 5) * 0.09f);
			var direction = _shrapnelDirections[i];
			var position = origin + direction * (speed * time) + _shrapnelGravity * (0.5f * 850f * time * time);
			if ( AirframeBreakup && AirBurst )
			{
				position += BreakupVelocity * (.46f * time / (1f + time));
				direction = (direction * speed + BreakupVelocity * (.46f / ((1f + time) * (1f + time))) + _shrapnelGravity * (850f * time)).Normal;
			}
			fragment.WorldPosition = position;
			fragment.WorldRotation = Rotation.LookAt( direction );
			var diameter = Size * (0.018f + (i % 4) * 0.004f) * fade;
			SatelliteFxMesh.Glow( fragment, new Vector3( diameter * 5.2f, diameter, diameter ),
				new Vector3( 1f, 0.57f + fade * 0.24f, 0.22f ), fade * 5f );
			var trail = _shrapnelTrails[i];
			if ( !trail.IsValid() ) continue;
			var trailTime = MathX.Clamp( time / 0.56f, 0f, 1f );
			var trailCenter = position - direction * (Size * 0.12f) + Vector3.Up * (24f * trailTime);
			var trailRadius = Size * (0.028f + 0.075f * trailTime);
			SatelliteFxMesh.Smoke( trail, trailCenter, new Vector3( trailRadius * 2.8f, trailRadius, trailRadius ),
				new Vector3( 0.31f, 0.27f, 0.23f ), fade * 0.70f * MathX.Clamp( elapsed / 0.06f, 0f, 1f ) );
		}
	}

	private bool FlashAvailable()
	{
		var active = 0;
		foreach ( var visual in Scene.GetAllComponents<SatelliteStrikePresentation>() )
			if ( visual._blastLight.IsValid() && visual._blastLight.Enabled ) active++;
		return active < 2;
	}

	private void CreatePressureWave( Model box, float age )
	{
		var material = Material.Load( "materials/satellite_support/support_blast_wave.vmat" );
		if ( box.IsValid() && !box.IsError && material.IsValid() && !material.IsError )
		{
			var proxy = BlastEffect( "Pressure front across terrain and air" );
			_pressureWave = proxy.Components.Create<ModelRenderer>( true );
			_pressureWave.Model = box;
			_pressureWave.MaterialOverride = material;
			SatelliteFxMesh.ConfigureProxy( _pressureWave );
			_usesProjectedWave = true;
		}
		else
		{
			var wave = Model.Load( "models/satellite_support/fx/ground_wave.vmdl" );
			if ( !wave.IsValid() || wave.IsError || wave.Bounds.Size.x <= 0f ) return;
			var plane = BlastEffect( "Ground pressure wave" );
			var normal = SurfaceNormal.LengthSquared > 0.5f ? SurfaceNormal.Normal : Vector3.Up;
			var reference = normal.z * normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
			var tangent = Vector3.Cross( normal, reference );
			if ( tangent.LengthSquared < 0.01f ) tangent = Vector3.Cross( normal, Vector3.Right );
			plane.LocalRotation = Rotation.LookAt( tangent.Normal, normal );
			plane.LocalPosition = normal * 3f;
			_pressureWave = plane.Components.Create<ModelRenderer>( true );
			_pressureWave.Model = wave;
		}
		_pressureWave.Attributes.Set( "StrikeOrigin", WorldPosition );
		_pressureWave.Attributes.Set( "SurfaceNormal", SurfaceNormal );
		_pressureWave.Attributes.Set( "StrikeHeat", _blast.Heat );
		UpdatePressureWave( age );
	}

	private void ShakeCamera( float age )
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var range = Size * (9f + _blast.Wave);
		var delta = camera.WorldPosition - WorldPosition;
		var strength = SatelliteBlastLook.ShockStrength( delta.Length, range );
		if ( age < 0.045f + MathX.Clamp( delta.Length / range, 0f, 1f ) * 0.83f ) return;
		_shakePending = false;
		if ( strength < 0.04f || age > 1.10f ) return;
		var system = Scene.Get<SatelliteStrikeSystem>();
		if ( system is not null && !system.TryReserveImpactShake() ) return;
		var impact = _blast.Shake * strength;
		camera.AddShake( impact * 0.80f, 24f, 0.38f + strength * 0.33f );
		camera.AddShake( impact * 0.33f, 9.5f, 0.59f + strength * 0.60f );
		var roll = Vector3.Dot( delta.Normal, camera.WorldRotation.Right ) * impact * 0.097f;
		camera.AddPunch( new Angles( -impact * 0.15f, 0f, roll ), 3.4f, 0.78f, impact * 0.095f );
	}

	private GameObject LocalEffect( string name )
	{
		var visual = new GameObject( GameObject, true, name );
		visual.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		visual.Tags.Add( "satellite_fx" );
		return visual;
	}

	private void StartWorldAudio( float age )
	{
		_flightReportPending = Kind is SatelliteFx.Shell or SatelliteFx.Bomb or SatelliteFx.Rocket or SatelliteFx.Canister;
		if ( Kind == SatelliteFx.Bomb && (Size > 0f || BombReleaseAudio) && age < 0.3f ) PlayAudio( true );
		if ( _flightReportPending && ImmediateFlightAudio )
		{
			// Legacy aircraft projectiles have an unknown contact time. Their nominal
			// lifetime must not postpone this short cue until after an early contact.
			_flightReportPending = false;
			if ( age < WhistleSeconds ) PlayAudio();
		}
		else if ( !_flightReportPending )
		{
			// A delayed impact still needs its attack, but joining mid-smoke must stay silent.
			var window = IsBlastImpact ? 1.6f : .4f;
			if ( !(IsImpact || IsLaunch || Kind is SatelliteFx.Cloud or SatelliteFx.ScreenSmoke) || age < window ) PlayAudio();
		}
		UpdateSustainAudio( age );
	}

	private string PrimaryAudioKey()
	{
		if ( !string.IsNullOrWhiteSpace( AudioOverride ) ) return AudioOverride;
		if ( MountFx == 8 && Kind == SatelliteFx.TracerImpact ) return "mount_ags_hit";
		return MountFx == 2 && Kind == SatelliteFx.TracerImpact ? "mount_flak_hit" : SoundFor( Kind );
	}

	private string SustainAudioKey()
	{
		if ( !string.IsNullOrWhiteSpace( SustainAudio ) ) return SustainAudio;
		if ( !string.IsNullOrWhiteSpace( AudioOverride ) ) return null;
		return Kind == SatelliteFx.Cloud ? "canister_vent" : null;
	}

	private float SustainSeconds() => Kind == SatelliteFx.Cloud ? Duration * .82f : Duration;

	private void UpdateSustainAudio( float age )
	{
		var key = SustainAudioKey();
		var lifetime = SustainSeconds();
		var camera = Scene.Camera;
		var gain = string.IsNullOrWhiteSpace( key ) ? 0f : SatelliteSpatialAudio.Gain( key );
		var envelope = MathX.Clamp( age / .18f, 0f, 1f ) * MathX.Clamp( (lifetime - age) / .50f, 0f, 1f );
		if ( PreviewOnly || SilentAudio || gain <= 0f || envelope <= 0f || age >= lifetime || !camera.IsValid() ||
			(camera.WorldPosition - WorldPosition).LengthSquared > SustainAudioRange * SustainAudioRange )
		{
			StopSustainAudio();
			return;
		}
		if ( key != _sustainKey ) StopSustainAudio();
		if ( _sustainAudio is null || !_sustainAudio.IsPlaying )
		{
			if ( Time.Now < _nextSustainAt ) return;
			_nextSustainAt = Time.Now + .35f;
			_sustainAudio = PlayWorldAudio( key );
			if ( _sustainAudio is null ) return;
			_sustainKey = key;
			_sustainVolume = _sustainAudio.Volume / gain * (SupportFollowUp ? .55f : 1f);
			// The streamed file can have no native handle yet. Start ambience without seeking.
		}
		_sustainAudio.Position = WorldPosition;
		_sustainAudio.Volume = _sustainVolume * gain * envelope;
	}

	private void StopSustainAudio()
	{
		_sustainAudio?.Stop( .08f );
		_sustainAudio = null;
		_sustainKey = null;
	}

	private void PlayAudio( bool release = false )
	{
		if ( PreviewOnly || SilentAudio ) return;
		var key = release ? "bomb_release" : PrimaryAudioKey();
		if ( key is null ) return;
		try
		{
			var moving = !release && (HasTrail || IsAircraft);
			// The engine and whistle envelopes below own the fade. A second fade on the handle can yield a zero starting volume.
			var sound = PlayWorldAudio( key, 0f, IsAircraft ? .14f : 0f );
			var grenadeImpact = MountFx == 8 && Kind == SatelliteFx.TracerImpact;
			if ( !release && (IsBlastImpact || grenadeImpact || IsLaunch && Kind != SatelliteFx.CanisterLaunch) )
				SatelliteReportMix.Project( sound, WorldPosition, Scene, IsBlastImpact );
			if ( sound is not null && SupportFollowUp && !release )
			{
				// Leave room for overlapping rockets, bombs and canisters without changing standalone weapons.
				if ( Kind == SatelliteFx.RocketLaunch || Kind == SatelliteFx.CanisterLaunch ) sound.Volume *= .76f;
				if ( HasTrail ) sound.Volume *= Kind == SatelliteFx.Bomb ? .48f : Kind == SatelliteFx.Rocket ? .78f : .68f;
			}
			if ( AirframeBreakup ) PlayImpactLayers( true );
			if ( IsBlastImpact && !release && !AirframeBreakup && HasImpactLayers )
			{
				var stacked = (Kind == SatelliteFx.BombImpact && !FullVolume) || (Kind == SatelliteFx.RocketImpact && SupportFollowUp);
				if ( sound is not null )
				{
					sound.Volume *= stacked ? (Kind == SatelliteFx.RocketImpact ? .84f : .56f) : Kind == SatelliteFx.ShellImpact ? 1.41f : 1.27f;
					if ( IsMine ) sound.Pitch *= MountFx == 5 ? 1.21f : 1.08f;
					else if ( IsFieldGun ) sound.Pitch *= MountFx == 7 ? 1.06f : .94f;
				}
				PlayImpactLayers( stacked );
				return;
			}
			if ( string.IsNullOrWhiteSpace( AudioOverride ) && (Kind is SatelliteFx.Cloud or SatelliteFx.ScreenSmoke) && (float)_age < 0.4f )
			{
				_cloudAudio = PlayWorldAudio( "cloud_release" );
				if ( SupportFollowUp && _cloudAudio is not null ) _cloudAudio.Volume *= .58f;
			}
			if ( !moving || sound is null ) return;
			_sound = sound;
			_soundKey = key;
			var gain = SatelliteSpatialAudio.Gain( key );
			_soundVolume = gain > 0f && sound.Volume > 0f ? sound.Volume / gain : 0.65f;
			if ( Kind == SatelliteFx.Rocket && !ImmediateFlightAudio ) _soundVolume *= 1.32f;
			var offset = IsAircraft || ImmediateFlightAudio ? (float)_age : MathX.Clamp( WhistleSeconds - (FlightEnd - (float)_age), 0f, WhistleSeconds );
			if ( offset > .045f ) sound.Time = offset;
			_sound.Parent = GameObject;
			_sound.FollowParent = false;
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support audio {key} could not play: {exception.Message}" );
		}
	}

	private SoundHandle PlayWorldAudio( string key, float fade = 0f, float doppler = 0f ) =>
		SilentAudio || PreviewOnly ? null : SatelliteSpatialAudio.Play( key,
			IsBlastImpact ? WorldPosition + SurfaceNormal * 12f : WorldPosition, fade, doppler );

	private bool HasImpactLayers => string.IsNullOrWhiteSpace( AudioOverride ) ||
		AudioOverride is "bomb_report" or "rocket_report" or "shell_report" or "airframe_wreck";

	private void PlayImpactLayers( bool stacked )
	{
		// These are additive support layers; dedicated/custom reports own their sound.
		if ( SilentAudio || (!AirframeBreakup && !HasImpactLayers) || (float)_age > 0.4f ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var distance = (camera.WorldPosition - WorldPosition).Length;
		if ( distance <= 2400f && ImpactLayerAvailable() )
		{
			_impactTransient = PlayWorldAudio( "impact_transient" );
			if ( _impactTransient is not null )
			{
				_impactTransient.Volume *= stacked ? .49f : .81f;
				var variation = Rotation.FromYaw( WorldPosition.x + WorldPosition.y ).Forward.y * 0.045f;
				_impactTransient.Pitch = ((Kind == SatelliteFx.BombImpact ? 0.79f : Kind == SatelliteFx.RocketImpact ? 1.02f : 0.93f) + variation) * SatelliteSpatialAudio.Pitch( "impact_transient" );
			}
		}
		if ( distance <= 3600f && ImpactLayerAvailable() )
		{
			_debrisAudio = PlayWorldAudio( "debris_tail" );
			if ( _debrisAudio is not null ) _debrisAudio.Volume *= stacked ? .085f : .19f;
		}
		if ( distance >= 1200f && distance <= 23200f && ImpactLayerAvailable() )
		{
			_distantAudio = PlayWorldAudio( "distant_tail" );
			if ( _distantAudio is not null ) _distantAudio.Volume *= stacked ? .32f : Kind == SatelliteFx.ShellImpact ? .82f : .67f;
		}
	}

	private bool ImpactLayerAvailable()
	{
		var active = 0;
		foreach ( var visual in Scene.GetAllComponents<SatelliteStrikePresentation>() )
		{
			if ( visual._impactTransient is not null && visual._impactTransient.IsPlaying ) active++;
			if ( visual._debrisAudio is not null && visual._debrisAudio.IsPlaying ) active++;
			if ( visual._distantAudio is not null && visual._distantAudio.IsPlaying ) active++;
		}
		return active < ImpactAudioLimit;
	}

	private void StopLayerAudio()
	{
		// Spatial one-shots are unparented. Let the last stones and distant reflection decay naturally.
		_cloudAudio?.Stop( 0.10f );
		_impactTransient = null;
		_debrisAudio = null;
		_distantAudio = null;
		_cloudAudio = null;
	}

	internal static string SoundFor( SatelliteFx effect )
	{
		return effect switch
		{
			SatelliteFx.Shell => "shell_flight",
			SatelliteFx.Rocket => "rocket_flight",
			SatelliteFx.Tracer or SatelliteFx.AircraftTracer => null,
			SatelliteFx.Bomb => "bomb_fall",
			SatelliteFx.Canister => "canister_flight",
			SatelliteFx.Helicopter => "rotor_pass",
			SatelliteFx.Bomber => "engine_pass",
			SatelliteFx.ShellImpact => "shell_report",
			SatelliteFx.RocketImpact => "rocket_report",
			SatelliteFx.BombImpact => "bomb_report",
			SatelliteFx.Cloud or SatelliteFx.ScreenSmoke => "canister_impact",
			SatelliteFx.TracerImpact => "tracer_impact",
			SatelliteFx.ShellLaunch => "artillery_launch",
			SatelliteFx.RocketLaunch => "rocket_launch",
			SatelliteFx.CanisterLaunch => "canister_launch",
			SatelliteFx.AircraftGunReport => "minigun_burst",
			SatelliteFx.AircraftCannonReport => "cannon_burst",
			_ => null
		};
	}

	private ModelRenderer GasVolume( int seed )
	{
		var gas = SatelliteFxMesh.AddAirDust( LocalEffect( "Muzzle smoke" ) );
		if ( gas.IsValid() )
		{
			if ( seed == 2 || seed == 3 )
			{
				gas.WorldRotation = WorldRotation;
				gas.Attributes.Set( "JetForward", WorldRotation.Forward );
				gas.Attributes.Set( "JetLeft", WorldRotation.Left );
			}
			else gas.WorldRotation = Rotation.Identity;
			gas.Enabled = false;
			gas.Attributes.Set( "PlumeSeed", WorldPosition + Vector3.Up * (VisualSeed + seed * 47f) );
		}
		return gas;
	}

	private void UpdateMountFlash( float age )
	{
		var field = IsFieldGun;
		var twin = MountFx == 2;
		var light = MountFx == 5;
		var size = MountFx == 8 ? 13.2f : MountFx == 7 ? 44f : MountFx == 6 ? 12f : field ? 62f : twin ? 23f : light ? 12f : IsMine ? 19f : 14f;
		var phase = MathX.Clamp( 1f - age / (field ? .103f : IsMine ? .062f : twin ? .075f : .065f), 0f, 1f );
		// Shape the flash with the same depth-clipped, turbulent volume as the gas.
		if ( _glow.IsValid() )
		{
			_glow.Enabled = phase > 0;
			if ( phase > 0 )
			{
				var r = size * (.26f + phase * .29f);
				var stretch = MountFx == 6 ? 1.92f : MountFx == 8 ? 1.58f : MountFx == 1 ? 2.45f : twin ? 1.65f : field ? 1.23f : 1f;
				var center = WorldPosition + WorldRotation.Forward * r * (MountFx == 8 ? .96f : MountFx == 6 ? 1.13f : field ? .35f : twin ? 1.83f : IsMine ? .46f : 2.1f);
				var fire = MountFx == 8 ? new Vector3( 7.6f,4.7f,2.1f ) : IsMine ? new Vector3( 2.85f,1.58f,.72f ) : new Vector3( 7.4f,3.8f,1.21f );
				SatelliteFxMesh.Smoke( _glow, center, new Vector3( r * stretch, r, r ), fire * phase, phase * 2.1f );
				_glow.Attributes.Set( "PlumeAge", age * 12f );
			}
		}
		if ( _flashWing.IsValid() )
		{
			_flashWing.Enabled = phase > 0;
			var r = size * (phase + .36f);
			var center = WorldPosition + WorldRotation.Forward * (field ? -4f : 1f);
			SatelliteFxMesh.Smoke( _flashWing, center, new Vector3(.47f,field ? 1.69f : 1.42f,.48f) * r * (MountFx == 6 ? .42f : 1f),
				new Vector3( 6.4f,3.18f,.94f ) * phase, phase * 1.52f );
			_flashWing.Attributes.Set( "PlumeAge", age * 15f );
		}
		if ( !_muzzleGas.IsValid() ) return;
		var t = MathX.Clamp( age / (MountFx == 8 ? .48f : field ? 1.56f : IsMine ? (light ? .66f : .95f) : .28f), 0f, 1f );
		var spread = t / (t + .17f);
		var radius = size * (.24f + spread * (field ? 1.72f : IsMine ? 1.42f : .76f));
		var drift = Vector3.Up * (t * size * 1.18f) + WorldRotation.Forward * size * spread * (field ? .31f : IsMine ? .85f : 1.32f);
		var gasColor = IsMine ? new Vector3( .57f,.55f,.5f ) : field ? new Vector3( .44f,.38f,.31f ) : new Vector3( .41f,.42f,.44f );
		gasColor += new Vector3( 2.8f,1.19f,.32f ) * phase * phase;
		for ( int i = 0; i < (field ? 2 : 1); ++i )
		{
			var gas = i == 0 ? _muzzleGas : _sideGas;
			if ( !gas.IsValid() ) continue;
			gas.Enabled = t < 1;
			if ( !gas.Enabled ) continue;
			var offset = field ? WorldRotation.Left * ((i == 0 ? 1f : -1f) * size * 1.92f * spread) : Vector3.Zero;
			SatelliteFxMesh.Smoke( gas, WorldPosition + offset + drift, new Vector3( radius, radius, radius * (field ? .77f : 1.15f) ),
				gasColor, (MountFx == 8 ? .74f : field ? 1.35f : IsMine ? .92f : .41f) * (1f - t) );
			gas.Attributes.Set( "PlumeAge", age * 2f );
		}
	}

	private void UpdateTracer( float age )
	{
		if ( !_glow.IsValid() ) return;
		var progress = MathX.Clamp( age / Duration, 0f, 1f );
		var aircraft = Kind == SatelliteFx.AircraftTracer;
		var length = MathX.Clamp( Size * (aircraft ? .22f : .12f), 28f, aircraft ? 320f : MountFx == 2 ? 262f : MountFx == 6 ? 78f : MountFx == 1 ? 93f : 126f );
		if ( length > Size ) length = Size;
		_glow.Enabled = progress < 1f;
		var travel = MathX.Clamp( Size * progress, length * 0.5f, Size - length * 0.5f );
		_glow.LocalPosition = Vector3.Forward * travel;
		var width = aircraft ? 10f : MountFx == 2 ? 4.5f : MountFx == 6 ? 2.1f : MountFx == 1 ? 1.9f : 2.8f;
		var color = aircraft ? new Vector3( 1f, .36f, .045f ) : new Vector3( 1f, .63f, .25f );
		var energy = aircraft ? 6f * (1f - progress * .42f) : 3.2f * (1f - progress * .64f);
		if ( MountFx > 0 )
		{
			color = MountFx == 6 ? new Vector3( 1f,.66f,.24f ) : MountFx == 2 ? new Vector3( 1f,.22f,.055f ) : new Vector3( 1f,.48f,.12f );
			energy *= MountFx == 2 ? 1.82f : 1.21f;
			_glow.Attributes.Set( "ExhaustOrigin", _glow.WorldPosition );
			_glow.Attributes.Set( "ExhaustAxis", WorldRotation.Forward / length );
		}
		SatelliteFxMesh.Glow( _glow, new Vector3( length, width, width ), color, energy );
	}

	protected override void OnUpdate()
	{
		var age = (float)_age;
		if ( SilentAudio ) StopWorldAudio();
		UpdateSustainAudio( age );
		if ( (PreviewOnly || (IsImpact || IsLaunch || IsTracer || Kind == SatelliteFx.ScreenSmoke) && Networking.IsHost) && age >= Duration )
		{
			GameObject.Destroy();
			return;
		}
		if ( age >= Duration )
		{
			if ( _mist.IsValid() ) _mist.Enabled = false;
			if ( _glow.IsValid() ) _glow.Enabled = false;
			if ( _beacon.IsValid() ) _beacon.Enabled = false;
			if ( IsAircraft ) UpdateAirframeVisibility( Duration );
			return;
		}
		if ( MountFx > 0 && IsLaunch ) { UpdateMountFlash( age ); return; }
		if ( IsFieldGun && Kind == SatelliteFx.Shell && _glow.IsValid() )
		{
			_glow.Enabled = true;
			_glow.LocalPosition = Vector3.Backward * 56f;
			SatelliteFxMesh.Glow( _glow, new Vector3( 98, 3, 3 ), new Vector3( 1f, .48f, .12f ), 2.2f );
		}
		if ( (MountFx == 2 || MountFx == 8) && Kind == SatelliteFx.TracerImpact && _glow.IsValid() )
		{
			var contact = MathX.Clamp( 1f - age / (MountFx == 8 ? .061f : .095f), 0f, 1f );
			_glow.Enabled = contact > 0f;
			if ( contact > 0f ) SatelliteFxMesh.Smoke( _glow, WorldPosition + SurfaceNormal * 6f, Vector3.One * (25f - 11f * contact), new Vector3( 7f,3.8f,.74f ) * contact, contact * 2f );
		}
		if ( IsTracer ) { UpdateTracer( age ); return; }
		if ( Kind is SatelliteFx.AircraftGunReport or SatelliteFx.AircraftCannonReport )
		{
			if ( !_glow.IsValid() ) return;
			var phase = MathX.Clamp( 1f - age / .058f, 0f, 1f );
			_glow.Enabled = phase > 0f;
			if ( !_glow.Enabled ) return;
			var radius = MathX.Clamp( Size, 8f, 34f ) * (.38f + .62f * phase);
			var cannon = Kind == SatelliteFx.AircraftCannonReport;
			_glow.LocalPosition = Vector3.Forward * (radius * .9f);
			_glow.Attributes.Set( "ExhaustOrigin", _glow.WorldPosition );
			_glow.Attributes.Set( "ExhaustAxis", WorldRotation.Backward / (radius * 2.1f) );
			SatelliteFxMesh.Glow( _glow, new Vector3( radius * 2.1f, radius * .54f, radius * .54f ), cannon ? new Vector3( 1f, .5f, .12f ) : new Vector3( 1f, .72f, .28f ), phase * (cannon ? 9f : 7f) );
			return;
		}
		if ( IsAircraft ) UpdateAirframeVisibility( age );
		if ( _beacon.IsValid() )
		{
			var phase = age % 1.42f;
			var pulse = 1f - MathX.Clamp( phase / .13f, 0f, 1f );
			_beacon.Enabled = pulse > 0f && SatelliteFlyover.VisibilityAt( age, Duration ) > .15f;
			if ( _beacon.Enabled ) SatelliteFxMesh.Glow( _beacon, new Vector3( 6, 6, 4 ), new Vector3( 1f, .10f, .034f ), pulse * 3.1f );
		}
		if ( _gunProfile is not null ) UpdateMinigun( age );
		if ( _flightReportPending && FlightEnd > .10f && age < FlightEnd && FlightEnd - age <= WhistleSeconds )
		{
			_flightReportPending = false;
			PlayAudio();
		}
		if ( _sound is not null )
		{
			var envelope = IsAircraft ? MathX.Clamp( age / .65f, 0f, 1f ) * MathX.Clamp( (Duration - age) / 3.4f, 0f, 1f ) :
				MathX.Clamp( age / .045f, 0f, 1f ) * MathX.Clamp( (FlightEnd - age) / (Kind == SatelliteFx.Shell || Kind == SatelliteFx.Bomb ? .034f : .095f), 0f, 1f );
			_sound.Volume = _soundVolume * envelope * SatelliteSpatialAudio.Gain( _soundKey );
			_sound.Position = WorldPosition;
		}
		var visible = age >= 0f && age < Duration;
		if ( _projectileBody.IsValid() ) _projectileBody.Enabled = visible;
		if ( IsPowered && _glow.IsValid() )
		{
			var flare = MathX.Clamp( (Duration * 0.92f - age) / 0.34f, 0f, 1f );
			_glow.Enabled = visible && flare > 0f;
			var flicker = Rotation.FromYaw( age * 5700f ).Forward.y;
			var canister = Kind == SatelliteFx.Canister;
			var length = (canister ? 16f : 31f) + 5f * flicker;
			var width = canister ? 6f : 9f;
			_glow.LocalPosition = Vector3.Backward * (22f + length * .42f);
			_glow.Attributes.Set( "ExhaustOrigin", _glow.WorldPosition );
			_glow.Attributes.Set( "ExhaustAxis", WorldRotation.Forward / length );
			SatelliteFxMesh.Glow( _glow, new Vector3( length, width, width ), canister ? new Vector3( 1f, 0.71f, 0.40f ) : new Vector3( 1f, 0.46f, 0.12f ), flare * (canister ? 2.3f : 4.1f) );
		}
		if ( _blast is not null ) UpdateBlast( age );
		if ( MountFx == 8 && !AirBurst && (_earth is not null || _grit is not null) ) UpdateGroundKick( age );
		if ( _wreckCloud is not null ) UpdateWreck( age );
		if ( AirBurst ) UpdateAirBurst( age );
		if ( _shrapnel is not null ) UpdateShrapnel( age );
		if ( Kind is SatelliteFx.ScreenSmoke or SatelliteFx.TracerImpact ) UpdateMistQuality( age );
		if ( Kind == SatelliteFx.TracerImpact && _mist.IsValid() )
		{
			var phase = MathX.Clamp( age / Duration, 0f, 1f );
			if ( BulletDust )
			{
				// A quick kick off the surface, then a soft upward drift in the same local volume.
				var spread = phase * (2f - phase);
				var center = WorldPosition + SurfaceNormal * (2f + 13f * spread) + Vector3.Up * (16f * phase);
				var width = 5f + 20f * spread;
				SatelliteFxMesh.Smoke( _mist, center, new Vector3( width, width, width * 1.24f ),
					new Vector3( .39f, .31f, .22f ), 1.15f * (1f - phase) );
				return;
			}
			if ( MountFx == 8 )
			{
				var lift = age / (age + .12f);
				var r = 6f + 30f * lift + phase * 15f;
				var at = WorldPosition + SurfaceNormal * (4f + lift * 14f) + Vector3.Up * (phase * 18f);
				SatelliteFxMesh.Smoke( _mist, at, new Vector3( r,r,r * .86f ), new Vector3( .085f,.074f,.064f ), (1f - phase) * 1.23f );
				_mist.Attributes.Set( "PlumeAge", age * 1.6f );
				return;
			}
			var radius = MountFx == 6 ? 4f + 21f * phase : MountFx == 2 ? 6f + 33f * phase * (2f - phase) : 3f + 18f * phase;
			SatelliteFxMesh.Smoke( _mist, WorldPosition + SurfaceNormal * (3f + 13f * phase),
				new Vector3( radius, radius, radius * 1.18f ), new Vector3( 0.23f, 0.20f, 0.17f ), (1f - phase) * 0.86f );
		}
		if ( Kind is SatelliteFx.Cloud or SatelliteFx.ScreenSmoke ) UpdateCloud( age );
		else if ( MountFx == 0 && HasTrail && (IsAircraft || visible) ) UpdateTrail( age );
	}

	private void UpdateMinigun( float age )
	{
		if ( _searchLamp.IsValid() )
		{
			var level = SatelliteFlyover.VisibilityAt( age, Duration );
			_searchLamp.Enabled = level > 0.1f;
			SatelliteFxMesh.Glow( _searchLamp, new Vector3( 10, 14, 10 ), new Vector3( 0.84f, 0.90f, 1f ), level * 6f );
		}
		var muzzle = WorldPosition + WorldRotation.Forward * 172f - WorldRotation.Up * 30f;
		// Do not replay a backlog of reports after a late spawn or a frame stall.
		if ( _nextGunShot < _gunProfile.Rounds && age >= _gunProfile.ShotAt( _nextGunShot ) )
		{
			while ( _nextGunShot < _gunProfile.Rounds && age >= _gunProfile.ShotAt( _nextGunShot ) ) ++_nextGunShot;
			if ( !SilentAudio && !PreviewOnly && age - _gunProfile.ShotAt( _nextGunShot - 1 ) < .09f )
				SatelliteSpatialAudio.Play( "heli_hawk", muzzle, doppler: .18f );
		}
		var clock = (age - _gunProfile.FirstShot) % _gunProfile.BurstInterval;
		var firing = age >= _gunProfile.FirstShot && age <= _gunProfile.ShotAt( _gunProfile.Rounds - 1 ) &&
			clock < _gunProfile.BurstSize * _gunProfile.Interval;
		if ( !_glow.IsValid() ) return;
		_glow.Enabled = firing;
		if ( !firing ) return;
		_glow.WorldPosition = muzzle + WorldRotation.Forward * 13f;
		var pulse = 1f - clock % _gunProfile.Interval / _gunProfile.Interval;
		SatelliteFxMesh.Glow( _glow, new Vector3( 20f + pulse * 17f, 12f + pulse * 7f, 12f + pulse * 7f ),
			new Vector3( 1f, 0.57f, 0.20f ), 2.5f + pulse * 4.6f );
	}

	private ModelRenderer[] _soil;
	private void UpdateSoil( float age )
	{
		var axis = SurfaceNormal.LengthSquared > .5f ? SurfaceNormal.Normal : Vector3.Up;
		var side = Vector3.Cross( axis, axis.z * axis.z > .64f ? Vector3.Forward : Vector3.Up ).Normal;
		var across = Vector3.Cross( axis, side );
		var u = 1f - MathX.Clamp( age / (IsMine ? .115f : .185f), 0f, 1f );
		var rise = 1f - u * u * u;
		for ( int i = 0; i < _soil.Length; i++ )
		{
			var puff = _soil[i];
			if ( !puff.IsValid() ) continue;
			bool skirt = i % 3 == 0;
			float life = (skirt ? 1.28f : .68f) + .09f * (i % 4);
			if ( !IsMine ) life *= 1.25f;
			var t = MathX.Clamp( age / life, 0f, 1f );
			if ( t >= 1f ) { puff.GameObject.Destroy(); continue; }
			var radial = Rotation.FromYaw( i * 137f + VisualSeed % 360 ).Forward;
			var spread = (side * radial.x + across * radial.y) * Size * (i == 0 ? 0f : skirt ? .74f : .27f + .06f * (i % 4));
			float h = Size * (skirt ? .14f : .64f + .19f * (i % 4)) * rise * (1f - t * t);
			var center = WorldPosition + axis * h + spread * (.66f * rise + .74f * t);
			var w = Size * (.085f + (skirt ? .68f : .102f) * rise + .42f * t);
			var dims = new Vector3( w, w, w ) + axis * axis * (h * .88f - w * .68f);
			puff.Attributes.Set( "PlumeAge", age * 2.8f );
			puff.Attributes.Set( "WreckHeat", i == 0 ? .98f * u : 0f );
			puff.WorldRotation = Rotation.Identity;
			SatelliteFxMesh.Smoke( puff, center, dims, new Vector3( .34f, .29f, .23f ), (skirt ? 1.75f : 3.2f) * (1f - t) * (1f - t) );
		}
	}

	private void UpdateBlast( float age )
	{
		if ( _soil is not null ) UpdateSoil( age );
		UpdateBlastQuality( age );
		if ( _shakePending ) ShakeCamera( age );
		UpdatePressureWave( age );
		if ( _blastLight.IsValid() ) UpdateSurfaceFlash( age );
		UpdateEmbers( age );
	}

	private void UpdateEmbers( float age )
	{
		if ( _embers is null ) return;
		var bullet = Kind == SatelliteFx.TracerImpact;
		if ( age >= 2f )
		{
			foreach ( var ember in _embers )
				if ( ember.IsValid() ) ember.GameObject.Destroy();
			_embers = null;
			return;
		}
		for ( var i = 0; i < _embers.Length; i++ )
		{
			var ember = _embers[i];
			if ( !ember.IsValid() ) continue;
			var lifetime = Kind == SatelliteFx.ShellImpact ? .11f + .024f * (i % 6) : bullet ? .09f + .032f * i : .36f + .11f * (i % 6) + _blast.Loft * .25f;
			var time = MathX.Clamp( age / lifetime, 0f, 1f );
			ember.Enabled = time < 1f;
			if ( !ember.Enabled ) continue;
			var direction = Rotation.FromYaw( WorldPosition.x * 0.37f + WorldPosition.y * 0.23f + 137.50776f * i ).Forward;
			var normal = SurfaceNormal.LengthSquared > 0.5f ? SurfaceNormal.Normal : Vector3.Up;
			if ( bullet && MountFx > 0 )
			{
				var basis = Rotation.LookAt( normal );
				direction = basis.Left * direction.x + basis.Up * direction.y;
			}
			var reach = bullet ? 9f + 5f * i : Size * (0.52f + 0.13f * (i % 4)) * _blast.Dust;
			var height = bullet ? 4f + i : Size * (0.14f + (i % 3) * 0.065f) * _blast.Loft;
			var travel = time * (1.65f - 0.65f * time);
			ember.LocalPosition = direction * reach * travel + normal * ((bullet ? 1f : 11f) + 4f * time * (1f - time) * height);
			ember.LocalRotation = Rotation.LookAt( direction * (reach * (1.65f - 1.30f * time)) + normal * (4f * height * (1f - 2f * time)) );
			var diameter = (Kind == SatelliteFx.ShellImpact ? .62f + .19f * (i % 4) : bullet ? .65f + i * .17f : 7f + Size * .034f + (i % 3) * 1.6f) * (1.0f - .60f * time);
			SatelliteFxMesh.Glow( ember, new Vector3( diameter * (3.4f + (1f - time) * 2.8f), diameter, diameter ),
				new Vector3( 1f, 0.67f - time * 0.29f, 0.29f - time * 0.19f ), (1f - time) * 3.1f );
		}
	}

	private void UpdateSurfaceFlash( float age )
	{
		var light = _blast.SurfaceFlashAt( age, Kind == SatelliteFx.BombImpact );
		if ( light <= 0f )
		{
			_blastLight.GameObject.Destroy();
			_blastLight = null;
			return;
		}
		var peak = 1f - MathX.Clamp( age / 0.12f, 0f, 1f );
		_blastLight.LightColor = new Color( light, light * (0.55f + peak * 0.23f), light * (0.26f + peak * 0.32f) );
	}

	private void UpdatePressureWave( float age )
	{
		if ( !_pressureWave.IsValid() ) return;
		var phase = MathX.Clamp( age / _blast.WaveTime, 0f, 1f );
		_pressureWave.Enabled = phase < 1f;
		if ( !_pressureWave.Enabled ) return;
		var radius = Size * _blast.Wave * SatelliteBlastLook.FrontScale( phase );
		_pressureWave.Attributes.Set( "StrikePhase", phase );
		if ( _usesProjectedWave )
		{
			_pressureWave.Attributes.Set( "StrikeWaveRadius", radius );
			_pressureWave.LocalPosition = SurfaceNormal * (radius * 0.10f);
			_pressureWave.GameObject.LocalScale = new Vector3( radius * 2.32f, radius * 2.32f, radius * 0.96f + 150f );
		}
		else
		{
			var scale = radius * 2f / _pressureWave.Model.Bounds.Size.x;
			_pressureWave.GameObject.LocalScale = new Vector3( scale, scale, 1f );
		}
	}

	private void UpdateTrail( float age )
	{
		if ( SatelliteVfxSettings.GetQuality() < 2 )
		{
			if ( _trail.IsValid() ) _trail.GameObject.Destroy();
			_trail = null;
			_hasTrailAnchor = false;
			return;
		}
		var bomber = Kind == SatelliteFx.Bomber;
		if ( bomber && SatelliteFlyover.VisibilityAt( age, Duration ) < 0.10f ) return;
		if ( !_trail.IsValid() )
		{
			using ( Scene.Push() )
			{
				var root = new GameObject( true, "Drifting support smoke" );
				root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				root.Tags.Add( "satellite_fx" );
				_trail = root.Components.Create<SatelliteSmokeTrail>( true );
				var color = bomber ? new Color( 0.80f, 0.84f, 0.88f, 0.23f ) :
					Kind == SatelliteFx.Canister ? new Color( 0.65f, 0.67f, 0.56f, 0.35f ) :
					IsPowered ? new Color( 0.77f, 0.74f, 0.68f, 0.49f ) : new Color( 0.74f, 0.72f, 0.69f, 0.28f );
				_trail.Configure( color, bomber ? 1.08f : IsPowered ? 1.90f : 0.66f,
					bomber ? 105f : IsPowered ? 45f : 22f, bomber ? 90f : IsPowered ? 91f : 33f );
			}
			_hasTrailAnchor = false;
		}
		var tail = WorldPosition - WorldRotation.Forward * (bomber ? 58f : IsPowered ? 24f : 9f);
		var lateral = WorldRotation.Right * 173f;
		var spacing = bomber ? 99f : IsPowered ? 36f : 64f;
		var delta = tail - _trailAnchor;
		if ( !_hasTrailAnchor || delta.Length > 720f )
		{
			_trailAnchor = tail;
			_hasTrailAnchor = true;
			if ( bomber )
			{
				_trail.Emit( tail + lateral );
				_trail.Emit( tail - lateral );
			}
			else _trail.Emit( tail, IsPowered ? WorldRotation.Forward : Vector3.Zero );
			return;
		}

		var step = delta.Normal * spacing;
		for ( var offset = spacing; offset <= delta.Length; offset += spacing )
		{
			_trailAnchor += step;
			if ( bomber )
			{
				_trail.Emit( _trailAnchor + lateral );
				_trail.Emit( _trailAnchor - lateral );
			}
			else _trail.Emit( _trailAnchor, IsPowered ? delta.Normal : Vector3.Zero );
		}
	}

	private void UpdateCloud( float age )
	{
		var open = MathX.Clamp( (age - 0.18f) / 1.7f, 0f, 1f );
		open *= open * (3f - 2f * open);
		if ( _canisterLid.IsValid() ) _canisterLid.LocalPosition = Vector3.Forward * (9f + 7f * open);
		if ( !_mist.IsValid() ) return;
		// Short ground jet, then slower buoyant expansion. All phases use the
		// replicated age, including when a quality change recreates the volume.
		var ageSeconds = MathX.Clamp( age, 0f, Duration );
		var jet = ageSeconds / (ageSeconds + .135f);
		var roll = ageSeconds * ageSeconds / (ageSeconds * ageSeconds + .88f);
		var drift = ageSeconds / (ageSeconds + 4f);
		var fade = MathX.Clamp( (Duration - ageSeconds) / 3.2f, 0f, 1f );
		fade *= fade * (3f - 2f * fade);
		_mist.Enabled = fade > .003f;
		if ( !_mist.Enabled ) return;
		var reach = Size * (.028f + .62f * jet + .45f * roll + .16f * drift);
		var height = Size * (.022f + .14f * jet + .30f * roll + .19f * drift);
		var wind = Rotation.FromYaw( WorldPosition.x * .21f + WorldPosition.y * .13f ).Forward;
		var center = WorldPosition + Vector3.Up * (height * .69f) + wind * (Size * drift * .2f);
		var density = (4.8f - 1.4f * roll) * fade * MathX.Clamp( ageSeconds * 19f, 0f, 1f );
		SatelliteFxMesh.Smoke( _mist, center, new Vector3( reach, reach, height ), new Vector3( .63f, .66f, .68f ), density );
		_mist.Attributes.Set( "PlumeAge", ageSeconds );
	}

	private void StopWorldAudio()
	{
		StopLayerAudio();
		StopSustainAudio();
		if ( _sound is null ) return;
		_sound.Parent = null;
		_sound.Stop( IsAircraft ? .28f : .075f );
		_sound = null;
	}

	protected override void OnDisabled() => StopWorldAudio();

	protected override void OnDestroy()
	{
		StopWorldAudio();
		if ( _shrapnel is not null )
			foreach ( var fragment in _shrapnel )
				if ( fragment.IsValid() ) fragment.GameObject.Destroy();
		if ( _shrapnelTrails is not null )
			foreach ( var trail in _shrapnelTrails )
				if ( trail.IsValid() ) trail.GameObject.Destroy();
	}
}

public static class SatelliteFxMesh
{
	internal static ModelRenderer AddAirflow( GameObject visual ) =>
		AddMesh( visual, "models/dev/sphere.vmdl", "materials/satellite_support/satellite_airflow.vmat" );

	internal static ModelRenderer AddGlow( GameObject visual )
	{
		var renderer = AddMesh( visual, "models/dev/sphere.vmdl", "materials/satellite_support/support_fragment.vmat" );
		if ( renderer.IsValid() ) renderer.Enabled = false;
		return renderer;
	}

	public static ModelRenderer AddAirDust( GameObject visual ) =>
		AddMesh( visual, "models/satellite_support/fx/blast_volume.vmdl", "materials/satellite_support/support_air_dust.vmat" );

	internal static ModelRenderer AddSmoke( GameObject visual, bool rocketTrail = false ) =>
		AddMesh( visual, "models/satellite_support/fx/blast_volume.vmdl", rocketTrail ?
			"materials/satellite_support/support_rocket_trail.vmat" : "materials/satellite_support/support_smoke_volume.vmat" );

	private static ModelRenderer AddMesh( GameObject visual, string mesh, string materialPath )
	{
		var model = Model.Load( mesh );
		var material = Material.Load( materialPath );
		if ( !model.IsValid() || model.IsError || !material.IsValid() || material.IsError )
		{
			visual.Destroy();
			return null;
		}
		var renderer = visual.Components.Create<ModelRenderer>( true );
		renderer.Model = model;
		renderer.MaterialOverride = material;
		ConfigureProxy( renderer );
		return renderer;
	}

	internal static void ConfigureProxy( ModelRenderer renderer )
	{
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		// Each proxy supplies its own volume transform and age to the shader.
		if ( renderer.SceneObject.IsValid() )
		{
			var obj = renderer.SceneObject;
			obj.Batchable = false;
			obj.Flags.IsOpaque = false;
			obj.Flags.IsTranslucent = true;
			obj.Flags.WantsPrePass = false;
		}
	}

	internal static void Glow( ModelRenderer model, Vector3 size, Vector3 color, float energy )
	{
		model.GameObject.LocalScale = size / model.Model.Bounds.Size;
		model.Attributes.Set( "FragmentColor", color );
		model.Attributes.Set( "FragmentEnergy", energy );
	}

	public static void Smoke( ModelRenderer model, Vector3 position, Vector3 radii, Vector3 color, float density, float lowerPadding = 0f )
	{
		model.WorldPosition = lowerPadding > 0f ? position - model.WorldRotation.Up * (lowerPadding * 0.5f) : position;
		model.GameObject.LocalScale = radii * 2f + new Vector3( 0f, 0f, lowerPadding );
		model.Attributes.Set( "PuffOrigin", position );
		model.Attributes.Set( "PuffRadius", radii );
		model.Attributes.Set( "PuffColor", color );
		model.Attributes.Set( "PuffDensity", density );
	}
}

public sealed class SatelliteSmokeTrail : Component
{
	private const int Capacity = 48;
	private readonly ModelRenderer[] _puffs = new ModelRenderer[Capacity];
	private readonly Vector3[] _origins = new Vector3[Capacity];
	private readonly float[] _born = new float[Capacity];
	private Color _color;
	private float _life;
	private float _diameter;
	private float _expansion;
	private float _lastEmission;
	private int _cursor;
	private int _capacity = Capacity;
	private bool _directional;
	internal GameObject AircraftSource { get; set; }
	internal bool IsRocketTrail => AircraftSource is not null;

	internal void Configure( Color color, float life, float diameter, float expansion, int capacity = 48 )
	{
		_capacity = (int)MathX.Clamp( capacity, 12, Capacity );
		_color = color;
		_life = life;
		_diameter = diameter;
		_expansion = expansion;
		_lastEmission = Time.Now;
	}

	internal void Emit( Vector3 position, Vector3 axis = default )
	{
		var capacity = SatelliteVfxSettings.GetQuality() == 2 ? 12 : _capacity;
		_cursor %= capacity;
		var puff = _puffs[_cursor];
		if ( !puff.IsValid() )
		{
			var part = new GameObject( GameObject, true, "Smoke puff" );
			part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			puff = SatelliteFxMesh.AddSmoke( part, IsRocketTrail );
			if ( !puff.IsValid() ) return;
			_puffs[_cursor] = puff;
		}
		_lastEmission = Time.Now;
		_origins[_cursor] = position;
		_born[_cursor] = _lastEmission;
		_directional = axis.Length > .5f;
		if ( _directional )
		{
			puff.WorldRotation = Rotation.LookAt( axis );
			puff.Attributes.Set( "PlumeAcross", axis.Normal );
			puff.Attributes.Set( "PlumeMode", -2f );
		}
		DrawPuff( puff, position, _diameter * .53f, _color.a );
		puff.Enabled = true;
		_cursor = (_cursor + 1) % capacity;
	}

	private void DrawPuff( ModelRenderer puff, Vector3 position, float radius, float density )
	{
		// Both powered trails sample every 36 units. Overlap without adding smoke mass.
		var length = _directional ? radius + 30f : radius;
		SatelliteFxMesh.Smoke( puff, position, new Vector3( length, radius, radius ),
			new Vector3( _color.r, _color.g, _color.b ) * .78f, density * radius / length );
	}

	protected override void OnUpdate()
	{
		var now = Time.Now;
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality < 2 ) { GameObject.Destroy(); return; }
		if ( now - _lastEmission > _life )
		{
			GameObject.Destroy();
			return;
		}
		for ( var i = 0; i < _capacity; i++ )
		{
			var puff = _puffs[i];
			if ( !puff.IsValid() ) continue;
			if ( quality == 2 && i >= 12 ) { puff.Enabled = false; continue; }
			var time = MathX.Clamp( (now - _born[i]) / _life, 0f, 1f );
			puff.Enabled = time < 1f;
			if ( !puff.Enabled ) continue;
			var fade = 1f - time;
			var position = _origins[i] + new Vector3( 7f, -4f, 24f ) * time;
			var radius = (_diameter + _expansion * time) * 0.55f;
			DrawPuff( puff, position, radius, _color.a * fade * fade );
		}
	}
}
