using Sandbox;

internal static class SatelliteSpatialAudio
{
	private const int ActiveCapacity = 128;
	private static readonly SatelliteAudioPlaybackState _state = new SatelliteAudioPlaybackState();
	private static readonly SatelliteAudioStudio _solo;
	internal static float Gain( string name ) => SatelliteAudioCatalog.Find( name )?.Gain ?? 1f;
	internal static float Pitch( string name ) => SatelliteAudioCatalog.Find( name )?.Pitch ?? 1f;

	// The handle may be live before the native sample is resident. Never query Duration here.
	internal static float StartupBlend( string key, float age )
	{
		float span = key == "airframes/rafale_start" ? 3.4f : key == "airframes/su35_start" ? 4.3f : 5.7f;
		float t = MathX.Clamp( age / span - .27f, 0f, 1f );
		return t * t * (3f - 2f * t);
	}

	// The event supplies its own range and falloff. The listener's transform supplies
	// direction and ear balance; these are world emitters, not sounds on the HUD.
	internal static SoundHandle Play( string name, Vector3 position, float fade = 0f, float doppler = 0f )
		=> Start( name, position, fade, doppler, false, false, false, 1f, 1f );

	internal static SoundHandle PlayLocal( string name, float volume = 1f, float pitch = 1f )
		=> Start( name, Vector3.Zero, 0f, 0f, true, false, false, volume, pitch );

	internal static SoundHandle Audition( string name, Vector3 position, bool local, float volume, float pitch )
		=> Start( name, position, 0f, 0f, local, false, true, volume, pitch );

	private static SoundHandle Start( string name, Vector3 position, float fade, float doppler, bool local, bool legacy, bool audition, float volume, float pitch )
	{
		if ( !audition && _state.Solo.IsValid() && _state.Solo.CanRun && _state.Solo.Solo ) return null;
		var entry = legacy ? null : SatelliteAudioCatalog.Find( name );
		var resource = entry?.Resource ?? SatelliteAudioCatalog.LegacyResource( name );
		if ( resource is null ) return null;
		if ( !audition )
		{
			for ( var i = _state.Count - 1; i >= 0; i-- )
				if ( _state.Active[i] is null || !_state.Active[i].IsPlaying ) { _state.Active[i] = _state.Active[--_state.Count]; _state.Active[_state.Count] = null; }
			// Keep a small reserve for the primary blast, even under sustained gunfire.
			var blast = name is "shell_report" or "rocket_report" or "bomb_report" or "airframe_wreck";
			if ( _state.Count >= (blast ? ActiveCapacity : ActiveCapacity - 8) ) return null;
		}
		var sound = local ? Sound.Play( resource ) : Sound.Play( resource, position, fade );
		var fallbackResource = legacy ? null : SatelliteAudioCatalog.LegacyResource( name );
		if ( sound is null && fallbackResource is not null && fallbackResource != resource )
		{
			sound = local ? Sound.Play( fallbackResource ) : Sound.Play( fallbackResource, position, fade );
			if ( sound is not null ) entry = null;
		}
		if ( sound is null ) return null;
		sound.SpacialBlend = local ? 0f : 1f;
		sound.DistanceAttenuation = !local;
		sound.DopplerScale = local ? 0f : doppler;
		if ( !legacy )
		{
			if ( !audition ) sound.Volume *= SatelliteAudioCatalog.SafeGain( volume );
			sound.Volume *= entry?.Gain ?? 1f;
			if ( !audition ) sound.Pitch *= SatelliteAudioCatalog.SafePitch( pitch );
			sound.Pitch *= entry?.Pitch ?? 1f;
		}
		if ( !audition ) _state.Active[_state.Count++] = sound;
		return sound;
	}

	// A scene-local developer opt-in. Direct engine and other add-on sounds are never altered.
	internal static void Isolate( SatelliteAudioStudio owner, bool enabled )
	{
		if ( !enabled ) { if ( _state.Solo == owner ) _state.Solo = null; return; }
		if ( !owner.IsValid() || !owner.CanRun || _state.Solo == owner ) return;
		for ( var i = 0; i < _state.Count; i++ ) _state.Active[i]?.Stop( .04f );
		for ( var i = 0; i < _state.Count; i++ ) _state.Active[i] = null;
		_state.Count = 0;
		_state.Solo = owner;
	}
}

internal sealed class SatelliteAudioPlaybackState
{
	internal readonly SoundHandle[] Active = new SoundHandle[128];
	internal int Count;
	internal SatelliteAudioStudio Solo;
}

// Preserve spatial direction, but don't muffle the report through the shooter's own hull.
public static class SatelliteReportMix
{
	public static void Project( SoundHandle handle, Vector3 origin, Scene scene, bool blast )
	{
		if ( handle is null || !scene.Camera.IsValid() ) return;
		var d = (scene.Camera.WorldPosition - origin).Length;
		if ( d >= 1800f ) return;
		var near = MathX.Clamp( (1800f - d) / 1100f, 0f, 1f );
		handle.SpacialBlend = 1f - .54f * near;
		if ( d < 750f ) handle.OcclusionEnabled = false;
		handle.Volume *= 1f + (blast ? 1.12f : .68f) * near;
	}
}
