using Sandbox;

public enum SatelliteStudioClass { Bomb, Artillery, Rocket, TracerImpact, SupportCloud }
public enum SatelliteStudioQuality { Low, Medium, High, Ultra }
public enum SatelliteStudioZone { Open, Wall, Room, Corridor, LowCeiling, Props, Dirt, Metal, Wood }
public enum SatelliteStudioVariant { Automatic, A, B, C }
public enum SatelliteStudioAction { Idle, Play, Replay, CompareABC, Stop, SavePreset, LoadPreset }

// The only entry point is an instance placed in the isolated lab scene.
public sealed class SatelliteVfxStudio : Component
{
	[Property] public SatelliteStudioAction Action { get; set; }
	[Property] public SatelliteStudioClass EffectClass { get; set; }
	[Property] public SatelliteStudioZone Zone { get; set; }
	[Property] public SatelliteStudioVariant Variant { get; set; }
	[Property] public SatelliteStudioQuality Quality { get; set; } = SatelliteStudioQuality.High;
	[Property] public int ScalePercent { get; set; } = 100;
	[Property] public int Seed { get; set; } = 107;
	[Property] public bool Smoke { get; set; } = true;
	[Property] public bool Fire { get; set; } = true;
	[Property] public bool Dust { get; set; } = true;
	[Property] public bool Loop { get; set; }
	// Zero plays the full authored duration. A short window is useful for comparing onsets.
	[Property] public int WindowSeconds { get; set; }
	[Property] public bool CollisionDebug { get; set; }
	[Property] public string Status { get; private set; } = "Ready";
	[Property] public float LiveFps { get; private set; }
	[Property] public int LiveParticles { get; private set; }
	[Property] public int PeakParticles { get; private set; }
	[Property] public string Comparison { get; private set; } = "";
	[Property] public string Collision { get; private set; } = "Off";

	private const string PresetPath = "satellite-vfx-studio-v1.txt";
	private const string PreviewPrefab = "effects/satellite_pyro_preview.prefab";
	private GameObject _root;
	private SatelliteStudioTake _last;
	private int _pass;
	private bool _playing;
	private float _begin, _end, _sampleAt;
	private int _frames;
	private int _restoreQuality;
	private bool _overrideQuality;
	private Vector3 _origin;

	protected override void OnStart()
	{
		Action = SatelliteStudioAction.Idle; // Never execute a command serialized into the scene.
		_sampleAt = RealTime.Now;
	}

	protected override void OnUpdate()
	{
		var command = Action;
		Action = SatelliteStudioAction.Idle;
		switch ( command )
		{
			case SatelliteStudioAction.Play: StartTake( Capture( false ) ); break;
			case SatelliteStudioAction.CompareABC: StartTake( Capture( true ) ); break;
			case SatelliteStudioAction.Replay:
				if ( _last != null ) StartTake( _last ); else Status = "No take to replay";
				break;
			case SatelliteStudioAction.Stop: StopTake(); Status = "Stopped"; break;
			case SatelliteStudioAction.SavePreset: SavePreset(); break;
			case SatelliteStudioAction.LoadPreset: LoadPreset(); break;
		}

		_frames++;
		var elapsed = RealTime.Now - _sampleAt;
		if ( elapsed >= 0.25f )
		{
			LiveFps = _frames / elapsed;
			_frames = 0;
			_sampleAt = RealTime.Now;
			LiveParticles = 0;
			if ( _root.IsValid() )
				foreach ( var effect in _root.GetComponentsInChildren<ParticleEffect>() )
					LiveParticles += effect.Particles.Count;
			if ( LiveParticles > PeakParticles ) PeakParticles = LiveParticles;
			if ( CollisionDebug && _playing ) SampleCollision(); else Collision = "Off";
		}
		if ( _playing && Time.Now >= _end ) FinishPass();
	}

	private SatelliteStudioTake Capture( bool compare ) => new SatelliteStudioTake
	{
		Class = EffectClass, Zone = Zone, Quality = Quality, Seed = Seed, Compare = compare, Loop = Loop,
		Variant = (int)MathX.Clamp( (int)Variant - 1, -1, 2 ), Scale = (int)MathX.Clamp( ScalePercent, 10, 400 ),
		Window = (int)MathX.Clamp( WindowSeconds, 0, 120 ), Layers = (Smoke ? 1 : 0) | (Fire ? 2 : 0) | (Dust ? 4 : 0)
	};

	private GameObject Marker( string name )
	{
		foreach ( var child in GameObject.Children ) if ( child.Name == name ) return child;
		return null;
	}

	private void StartTake( SatelliteStudioTake take )
	{
		var origin = Marker( "Origin_" + take.ZoneName() );
		var view = Marker( "Camera_" + take.ZoneName() );
		if ( !origin.IsValid() || !view.IsValid() ) { Status = "Missing lab markers: " + take.ZoneName(); return; }
		StopTake();
		_origin = origin.WorldPosition;
		var camera = Scene.Camera;
		if ( camera.IsValid() && camera.GameObject.Name == "Lab Capture Camera" )
		{
			camera.WorldPosition = view.WorldPosition;
			camera.WorldRotation = view.WorldRotation;
		}
		_last = take;
		_pass = 0;
		Comparison = "";
		_restoreQuality = SatelliteVfxSettings.GetQuality();
		_overrideQuality = true;
		SatelliteVfxSettings.SetQuality( (int)take.Quality );
		BeginPass();
	}

	private void BeginPass()
	{
		ClearRoot();
		var variant = _last.Compare ? _pass : _last.Variant;
		_root = Sandbox.GameObject.Clone( PreviewPrefab, new Transform( _origin ), null, false, "Studio preview" );
		if ( !_root.IsValid() ) { StopTake(); Status = "Preview prefab unavailable"; return; }
		_root.NetworkMode = NetworkMode.Never;
		_root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var fx = _root.GetComponent<SatelliteStrikePresentation>( true );
		if ( !fx.IsValid() ) { StopTake(); Status = "Preview presentation missing"; return; }
		_begin = Time.Now;
		_last.Configure( fx );
		fx.StartedAt = _begin;
		fx.PreviewVariant = variant;
		_end = _begin + (_last.Window > 0 && _last.Window < fx.Duration ? _last.Window : fx.Duration);
		PeakParticles = 0;
		_playing = true;
		_root.Enabled = true;
		Status = "Playing " + VariantName( variant ) + " | " + _last.ZoneName() + " | seed " + _last.Seed;
	}

	private static string VariantName( int variant ) => variant switch { 0 => "A", 1 => "B", 2 => "C", _ => "Auto" };

	private void FinishPass()
	{
		if ( _last.Compare )
		{
			Comparison += VariantName( _pass ) + ": " + PeakParticles + " peak   ";
			if ( ++_pass < 3 ) { BeginPass(); return; }
		}
		if ( _last.Loop ) { _pass = 0; Comparison = ""; BeginPass(); return; }
		StopTake();
		Status = "Finished";
	}

	private void ClearRoot()
	{
		if ( _root.IsValid() ) _root.Destroy();
		_root = null;
		LiveParticles = 0;
	}

	private void StopTake()
	{
		_playing = false;
		ClearRoot();
		Collision = "Off";
		if ( _overrideQuality ) SatelliteVfxSettings.SetQuality( _restoreQuality );
		_overrideQuality = false;
	}

	protected override void OnDisabled() => StopTake();
	protected override void OnDestroy() => StopTake();

	private void SampleCollision()
	{
		// Local stage probes, independent of the particles' own collision solver.
		var from = _origin + Vector3.Up * 8f;
		Collision = "floor " + Probe( from, Vector3.Down, 128f ) + " | roof " + Probe( from, Vector3.Up, 512f )
			+ " | +X " + Probe( from, Vector3.Forward, 512f ) + " | -X " + Probe( from, Vector3.Backward, 512f )
			+ " | +Y " + Probe( from, Vector3.Left, 512f ) + " | -Y " + Probe( from, Vector3.Right, 512f );
	}

	private string Probe( Vector3 from, Vector3 direction, float reach )
	{
		var hit = Scene.Trace.Ray( from, from + direction * reach ).WithoutTags( "satellite_fx", "trigger" ).Run();
		DebugOverlay.Trace( hit, 0.3f );
		if ( hit.StartedSolid ) return "inside";
		return hit.Hit ? $"{MathX.CeilToInt( (hit.EndPosition - from).Length )}u" : "clear";
	}

	private void SavePreset()
	{
		var p = Capture( false );
		FileSystem.Data.WriteAllText( PresetPath, $"1|{(int)p.Class}|{(int)p.Zone}|{p.Variant}|{(int)p.Quality}|{p.Scale}|{p.Seed}|{p.Layers}|{p.Window}|{(p.Loop ? 1 : 0)}" );
		Status = "Preset saved";
	}

	private void LoadPreset()
	{
		if ( !FileSystem.Data.FileExists( PresetPath ) ) { Status = "No saved preset"; return; }
		var f = FileSystem.Data.ReadAllText( PresetPath ).Split( '|' );
		if ( f.Length != 10 || f[0] != "1" ) { Status = "Unrecognized preset"; return; }
		EffectClass = (SatelliteStudioClass)MathX.Clamp( f[1].ToInt(), 0, 4 );
		Zone = (SatelliteStudioZone)MathX.Clamp( f[2].ToInt(), 0, 8 );
		Variant = (SatelliteStudioVariant)(MathX.Clamp( f[3].ToInt( -1 ), -1, 2 ) + 1);
		Quality = (SatelliteStudioQuality)MathX.Clamp( f[4].ToInt( 2 ), 0, 3 );
		ScalePercent = (int)MathX.Clamp( f[5].ToInt( 100 ), 10, 400 );
		Seed = f[6].ToInt( 107 );
		var layers = (int)MathX.Clamp( f[7].ToInt( 7 ), 0, 7 );
		Smoke = (layers & 1) != 0;
		Fire = (layers & 2) != 0;
		Dust = (layers & 4) != 0;
		WindowSeconds = (int)MathX.Clamp( f[8].ToInt(), 0, 120 );
		Loop = f[9] == "1";
		Status = "Preset loaded; choose Play";
	}
}

// One snapshot drives all passes including replay. Never instantiate a gameplay entity.
public sealed class SatelliteStudioTake
{
	public SatelliteStudioClass Class;
	public SatelliteStudioQuality Quality;
	public SatelliteStudioZone Zone;
	public int Variant, Seed, Scale, Layers, Window;
	public bool Compare, Loop;

	public string ZoneName() => Zone switch
	{
		SatelliteStudioZone.Wall => "Wall", SatelliteStudioZone.Room => "Room", SatelliteStudioZone.Corridor => "Corridor",
		SatelliteStudioZone.LowCeiling => "LowCeiling", SatelliteStudioZone.Props => "Props", SatelliteStudioZone.Dirt => "Dirt",
		SatelliteStudioZone.Metal => "Metal", SatelliteStudioZone.Wood => "Wood", _ => "Open"
	};

	public void Configure( SatelliteStrikePresentation fx )
	{
		var kind = SatelliteFx.BombImpact;
		var size = 205f;
		var duration = 45f;
		switch ( Class )
		{
			case SatelliteStudioClass.Artillery: kind = SatelliteFx.ShellImpact; size = 155f; duration = 30f; break;
			case SatelliteStudioClass.Rocket: kind = SatelliteFx.RocketImpact; size = 175f; duration = 28f; break;
			case SatelliteStudioClass.TracerImpact: kind = SatelliteFx.TracerImpact; size = 20f; duration = 0.92f; break;
			case SatelliteStudioClass.SupportCloud: kind = SatelliteFx.Cloud; size = 475f; duration = 17f; break;
		}
		fx.PreviewOnly = true;
		fx.Effect = (int)kind;
		fx.Size = size * Scale * 0.01f;
		fx.Duration = duration;
		fx.FullVolume = true;
		fx.SurfaceNormal = Vector3.Up;
		fx.VisualSeed = Seed;
		fx.PreviewLayers = Layers;
		fx.PreviewVariant = Variant;
	}
}
