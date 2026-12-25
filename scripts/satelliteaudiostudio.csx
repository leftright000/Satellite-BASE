using Sandbox;

public enum SatelliteAudioStudioAction { Idle, Play, Stop, ReloadCatalog, SavePreset, LoadPreset }

// Explicit developer-only scene component. It creates no gameplay entities and never starts on scene load.
[Title( "Audio Debug Studio" ), Icon( "equalizer" )]
public sealed class SatelliteAudioStudio : Component
{
	[Property] public bool DeveloperEnabled { get; set; }
	[Property] public bool ShowPanel { get; set; } = true;
	[Property] public SatelliteAudioStudioAction Action { get; set; }
	[Property] public string Category { get; set; } = "All";
	[Property] public string Key { get; set; } = "interceptor";
	[Property, Range( 0f, 4f )] public float Gain { get; set; } = 1f;
	[Property, Range( .25f, 3f )] public float Pitch { get; set; } = 1f;
	[Property] public bool Loop { get; set; }
	[Property] public bool LocalAudition { get; set; } = true;
	[Property] public bool Solo { get; set; }
	[Property] public Vector3 SourceOffset { get; set; } = new Vector3( 192f, 0f, 48f );
	[Property] public string Status { get; private set; } = "Disabled; enable in editor Play";
	internal bool CanRun => Game.IsEditor && Game.IsPlaying && DeveloperEnabled;
	internal const string PresetPath = "satellite-audio-studio-v1.tsv";
	private SoundHandle _sound;
	private GameObject _ui;
	private SatelliteAudioStudioPanel _panel;
	private string _playingKey;
	private bool _local, _playing, _authoredLoop, _cursorOwned, _previousCursor;
	private float _sourceAge, _checkAt, _auditionBaseVolume, _auditionBasePitch;

	// Entry point for run_csharp in Aircraft_Test. No command is serialized and no sound is started.
	public static SatelliteAudioStudio Open()
	{
		if ( !Game.IsEditor || !Game.IsPlaying ) return null;
		foreach ( var existing in Game.ActiveScene.GetAllComponents<SatelliteAudioStudio>() )
		{
			existing.DeveloperEnabled = true; existing.ShowPanel = true;
			return existing;
		}
		var root = new GameObject( true, "Audio Debug Studio" );
		root.NetworkMode = NetworkMode.Never;
		root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var studio = root.Components.Create<SatelliteAudioStudio>();
		studio.DeveloperEnabled = true;
		return studio;
	}

	protected override void OnStart() => Action = SatelliteAudioStudioAction.Idle;

	protected override void OnUpdate()
	{
		if ( !CanRun ) { Action = SatelliteAudioStudioAction.Idle; Cleanup(); return; }
		SatelliteSpatialAudio.Isolate( this, Solo );
		UpdatePanel();
		var command = Action;
		Action = SatelliteAudioStudioAction.Idle;
		switch ( command )
		{
			case SatelliteAudioStudioAction.Play: StartTake(); break;
			case SatelliteAudioStudioAction.Stop: StopTake(); Status = "Stopped"; break;
			case SatelliteAudioStudioAction.ReloadCatalog:
				StopTake(); SatelliteAudioCatalog.Reload(); Status = SatelliteAudioCatalog.Status(); break;
			case SatelliteAudioStudioAction.SavePreset: SavePreset(); break;
			case SatelliteAudioStudioAction.LoadPreset: LoadPreset(); break;
		}
		if ( _playing && LocalAudition != _local ) { _local = LocalAudition; BeginClip(); }
		if ( !_playing || _sound is null ) return;
		ApplyAuditionControls();
		var pitch = _sound.Pitch;
		if ( !_local ) _sound.Position = WorldPosition + SourceOffset;
		// An authored loop is already seam-safe in the sound asset: leave it running natively.
		if ( _authoredLoop && Loop && _sound.IsPlaying ) return;
		_sourceAge += Time.Delta * pitch;
		// Check completion at most four times a second. A failed resource is never retried automatically.
		if ( Time.Now < _checkAt ) return;
		_checkAt = Time.Now + .25f;
		var duration = _sound.SoundFile?.Duration ?? 0f;
		if ( !_sound.IsPlaying || (duration > 0f && _sourceAge >= duration) )
		{
			var finished = _sound.IsPlaying || duration > 0f;
			if ( Loop && finished ) BeginClip();
			else { StopTake(); Status = finished ? "Finished" : "Sound unavailable or playback finished"; }
		}
	}

	private void StartTake()
	{
		StopTake();
		var selected = SatelliteAudioCatalog.Find( Key );
		if ( selected is null ) { Status = "Select a catalog key first"; return; }
		_playingKey = Key;
		_local = LocalAudition;
		_authoredLoop = selected.Loop;
		BeginClip();
	}

	private void BeginClip()
	{
		_sound?.Stop( 0f );
		_sourceAge = 0f;
		_checkAt = Time.Now + .25f;
		_sound = SatelliteSpatialAudio.Audition( _playingKey, WorldPosition + SourceOffset, _local, 1f, 1f );
		_playing = _sound is not null;
		if ( _playing )
		{
			_auditionBaseVolume = _sound.Volume;
			_auditionBasePitch = _sound.Pitch;
			ApplyAuditionControls();
		}
		Status = _playing ? $"Playing {_playingKey} | {(_local ? "local" : "world source")}" : "Sound unavailable";
	}

	private void ApplyAuditionControls()
	{
		_sound.Volume = _auditionBaseVolume * SatelliteAudioCatalog.SafeGain( Gain );
		_sound.Pitch = _auditionBasePitch * SatelliteAudioCatalog.SafePitch( Pitch );
	}

	private void StopTake() { _playing = false; _sound?.Stop( .04f ); _sound = null; }

	private void UpdatePanel()
	{
		if ( !ShowPanel ) { ClearPanel(); return; }
		if ( !_ui.IsValid() )
		{
			_ui = new GameObject( GameObject, true, "Audio Studio panel" );
			_ui.NetworkMode = NetworkMode.Never;
			_ui.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_panel = null;
		}
		if ( _panel is not null ) return;
		var screen = _ui.GetComponent<ScreenPanel>( true );
		if ( !screen.IsValid() ) screen = _ui.Components.Create<ScreenPanel>();
		// ScreenPanel's native root may become available after the component's first tick.
		var root = screen.GetPanel();
		if ( root is null ) return;
		// Recover an existing panel when editor hot reload retains the old UI object.
		foreach ( var child in root.Children ) if ( child is SatelliteAudioStudioPanel existing && existing.Studio == this ) { _panel = existing; break; }
		if ( _panel is null ) _panel = root.AddChild<SatelliteAudioStudioPanel>();
		_panel.Studio = this;
		if ( !_cursorOwned ) { _previousCursor = Mouse.Visible; _cursorOwned = true; }
		Mouse.Visible = true;
	}

	private void ClearPanel()
	{
		if ( _ui.IsValid() ) _ui.Destroy();
		_ui = null;
		_panel = null;
		if ( _cursorOwned ) Mouse.Visible = _previousCursor;
		_cursorOwned = false;
	}
	private void Cleanup() { StopTake(); SatelliteSpatialAudio.Isolate( this, false ); ClearPanel(); }
	protected override void OnDisabled() => Cleanup();
	protected override void OnDestroy() => Cleanup();

	internal string PresetText()
	{
		var culture = System.Globalization.CultureInfo.InvariantCulture;
		return "key\tcategory\tgain\tpitch\tloop\tlocal\tsolo\tx\ty\tz\n" +
			$"{Key}\t{Category}\t{SatelliteAudioCatalog.SafeGain( Gain ).ToString( culture )}\t{SatelliteAudioCatalog.SafePitch( Pitch ).ToString( culture )}\t{(Loop ? 1 : 0)}\t{(LocalAudition ? 1 : 0)}\t{(Solo ? 1 : 0)}\t{SourceOffset.x.ToString( culture )}\t{SourceOffset.y.ToString( culture )}\t{SourceOffset.z.ToString( culture )}\n";
	}

	internal bool ApplyPreset( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return false;
		var lines = text.Trim().Split( '\n' );
		var lineCount = 0; foreach ( var line in lines ) lineCount++;
		if ( lineCount != 2 || lines[0].TrimEnd( '\r' ) != "key\tcategory\tgain\tpitch\tloop\tlocal\tsolo\tx\ty\tz" ) return false;
		var f = lines[1].TrimEnd( '\r' ).Split( '\t' );
		var fieldCount = 0; foreach ( var field in f ) fieldCount++;
		if ( fieldCount != 10 || f[0].Length == 0 || f[1].Length == 0 ) return false;
		var gain = SatelliteAudioCatalog.ReadNumber( f[2], float.NaN ); var pitch = SatelliteAudioCatalog.ReadNumber( f[3], float.NaN );
		var x = SatelliteAudioCatalog.ReadNumber( f[7], float.NaN ); var y = SatelliteAudioCatalog.ReadNumber( f[8], float.NaN ); var z = SatelliteAudioCatalog.ReadNumber( f[9], float.NaN );
		if ( !float.IsFinite( gain ) || gain < 0f || gain > 4f || !float.IsFinite( pitch ) || pitch < .25f || pitch > 3f ||
			!float.IsFinite( x ) || !float.IsFinite( y ) || !float.IsFinite( z ) ||
			(f[4] != "0" && f[4] != "1") || (f[5] != "0" && f[5] != "1") || (f[6] != "0" && f[6] != "1") ) return false;
		Key = f[0]; Category = f[1]; Gain = gain; Pitch = pitch; Loop = f[4] == "1";
		LocalAudition = f[5] == "1"; Solo = f[6] == "1"; SourceOffset = new Vector3( x, y, z );
		return true;
	}

	private void SavePreset()
	{
		try { FileSystem.Data.WriteAllText( PresetPath, PresetText() ); Status = "Saved Data/" + PresetPath; }
		catch { Status = "Could not save audition preset"; }
	}
	private void LoadPreset()
	{
		StopTake();
		try
		{
			Status = FileSystem.Data.FileExists( PresetPath ) && ApplyPreset( FileSystem.Data.ReadAllText( PresetPath ) ) ? "Preset loaded; choose Play" : "Preset missing or invalid";
		}
		catch { Status = "Could not read audition preset"; }
	}
}
