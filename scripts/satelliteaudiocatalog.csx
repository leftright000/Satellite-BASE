using Sandbox;

// The TSV is mounted content, not a generated C# routing list. Reload swaps a whole valid snapshot.
internal static class SatelliteAudioCatalog
{
	internal const string ConfigPath = "audio/satellite_audio.tsv";
	private static readonly SatelliteAudioCatalogState _state = new SatelliteAudioCatalogState();
	internal static int Revision() => _state.Revision;
	internal static string Status() => _state.Status;
	internal static SatelliteAudioTable Table() { EnsureLoaded(); return _state.Table; }

	private static void EnsureLoaded() { if ( !_state.Loaded ) Reload(); }
	internal static bool Reload()
	{
		_state.Loaded = true;
		try
		{
			if ( !FileSystem.Mounted.FileExists( ConfigPath ) ) { _state.Status = "Catalog missing; retained previous routes or legacy defaults"; return false; }
			var next = SatelliteAudioTable.Parse( FileSystem.Mounted.ReadAllText( ConfigPath ) );
			if ( next is null ) { _state.Status = "Invalid catalog; retained previous routes or legacy defaults"; return false; }
			_state.Table = next;
			_state.Revision++;
			_state.Status = $"Loaded {next.Count} entries from {ConfigPath}";
			return true;
		}
		catch
		{
			_state.Status = "Catalog unavailable; retained previous routes or legacy defaults";
			return false;
		}
	}

	internal static SatelliteAudioEntry Find( string name ) => Table()?.Find( name );
	internal static string LegacyResource( string name )
	{
		if ( name == "su35_burst" ) return "sounds/satellite_support/release01/su35_burst.sound";
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		var path = name.Trim().Replace( '\\', '/' ).ToLowerInvariant();
		if ( !path.StartsWith( "sounds/" ) ) path = "sounds/satellite_support/" + path;
		if ( !path.EndsWith( ".sound" ) ) path += ".sound";
		if ( path == "sounds/satellite_support/airframes/jet_start.sound" || path == "sounds/satellite_support/airframes/rotor_start.sound" )
			path = "sounds/satellite_support/airframes/starter.sound";
		if ( path == "sounds/satellite_support/airframes/jet_rundown.sound" || path == "sounds/satellite_support/airframes/rotor_stop.sound" )
			path = "sounds/satellite_support/airframes/rundown.sound";
		if ( path == "sounds/satellite_support/airframes/ka50_start.sound" || path == "sounds/satellite_support/airframes/ka27m_start.sound" ||
			path == "sounds/satellite_support/airframes/f22_start.sound" || path == "sounds/satellite_support/airframes/rafale_start.sound" ||
			path == "sounds/satellite_support/airframes/su35_start.sound" || path == "sounds/satellite_support/airframes/tu160_start.sound" )
			path = "sounds/satellite_support/airframes/starter.sound";
		if ( path == "sounds/satellite_support/airframes/ka50_stop.sound" || path == "sounds/satellite_support/airframes/ka27m_stop.sound" ||
			path == "sounds/satellite_support/airframes/f22_stop.sound" || path == "sounds/satellite_support/airframes/rafale_stop.sound" ||
			path == "sounds/satellite_support/airframes/su35_stop.sound" || path == "sounds/satellite_support/airframes/tu160_stop.sound" )
			path = "sounds/satellite_support/airframes/rundown.sound";
		return path.Contains( ".." ) || path.Contains( ":" ) ? null : path;
	}

	internal static float SafeGain( float value ) => float.IsFinite( value ) ? MathX.Clamp( value, 0f, 4f ) : 1f;
	internal static float SafePitch( float value ) => float.IsFinite( value ) ? MathX.Clamp( value, .25f, 3f ) : 1f;
	internal static float ReadNumber( string text, float fallback )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return fallback;
		// Invariant float formatting uses exponents for tiny/large offsets. Accumulate
		// in double so the final float conversion also roundtrips its finite extremes.
		var value = text.Trim(); var sign = 1d; var index = 0; var fraction = false; var place = 1d; var any = false; var number = 0d;
		if ( value.StartsWith( "-" ) ) { sign = -1d; index = 1; }
		else if ( value.StartsWith( "+" ) ) index = 1;
		for ( ; index < value.Length; index++ )
		{
			var character = value[index];
			if ( character == 'e' || character == 'E' ) break;
			if ( character == '.' && !fraction ) { fraction = true; continue; }
			if ( character < '0' || character > '9' ) return fallback;
			any = true;
			var digit = character - '0';
			if ( fraction ) { place *= .1d; number += digit * place; }
			else number = number * 10d + digit;
		}
		if ( !any ) return fallback;
		if ( index < value.Length )
		{
			index++;
			var negativeExponent = false;
			if ( index < value.Length && (value[index] == '+' || value[index] == '-') ) { negativeExponent = value[index] == '-'; index++; }
			if ( index >= value.Length ) return fallback;
			var exponent = 0;
			for ( ; index < value.Length; index++ )
			{
				var character = value[index];
				if ( character < '0' || character > '9' ) return fallback;
				exponent = exponent * 10 + character - '0';
				if ( exponent > 400 ) return fallback;
			}
			for ( var i = 0; i < exponent; i++ ) number = negativeExponent ? number / 10d : number * 10d;
		}
		var result = (float)(sign * number);
		return float.IsFinite( result ) ? result : fallback;
	}
}

internal sealed class SatelliteAudioCatalogState
{
	internal SatelliteAudioTable Table;
	internal bool Loaded;
	internal int Revision;
	internal string Status = "Not loaded";
}

internal sealed class SatelliteAudioEntry
{
	public string Key, Resource, Category;
	public float Gain = 1f, Pitch = 1f;
	// Describes the authored source. Lifetime and restart policy remain with each source owner.
	public bool Loop;
}

internal sealed class SatelliteAudioTable
{
	private const int Capacity = 256;
	private readonly string[] _keys = new string[Capacity];
	private readonly SatelliteAudioEntry[] _entries = new SatelliteAudioEntry[Capacity];
	internal int Count { get; private set; }
	internal SatelliteAudioEntry EntryAt( int index ) => index >= 0 && index < Count ? _entries[index] : null;

	private static string Key( string name )
	{
		var key = (name ?? "").Trim().Replace( '\\', '/' ).ToLowerInvariant();
		if ( key.StartsWith( "sounds/satellite_support/" ) ) key = key.Substring( 25 );
		if ( key.EndsWith( ".sound" ) ) key = key.Substring( 0, key.Length - 6 );
		if ( key.StartsWith( "airframes/" ) ) key = key.Substring( 10 );
		if ( key == "starter" ) return "jet_start";
		if ( key == "rundown" ) return "jet_rundown";
		return key;
	}

	internal SatelliteAudioEntry Find( string name )
	{
		var key = Key( name );
		for ( var i = 0; i < Count; i++ ) if ( _keys[i] == key ) return _entries[i];
		return null;
	}
	private bool Contains( string key )
	{
		for ( var i = 0; i < Count; i++ ) if ( _keys[i] == key ) return true;
		return false;
	}
	private static int Column( string[] fields, string name )
	{
		var i = 0;
		foreach ( var field in fields ) { if ( field.Trim().ToLowerInvariant() == name ) return i; i++; }
		return -1;
	}
	private static int FieldCount( string[] fields )
	{
		var count = 0;
		foreach ( var field in fields ) count++;
		return count;
	}

	internal static SatelliteAudioTable Parse( string text )
	{
		if ( string.IsNullOrWhiteSpace( text ) ) return null;
		var table = new SatelliteAudioTable();
		var keyAt = -1; var resourceAt = -1; var gainAt = -1; var pitchAt = -1; var loopAt = -1; var categoryAt = -1;
		var columns = 0;
		foreach ( var raw in text.Split( '\n' ) )
		{
			var line = raw.Trim( '\r', '\uFEFF', ' ' );
			if ( line.Length == 0 || line.StartsWith( "#" ) ) continue;
			var fields = line.Split( '\t' );
			if ( columns == 0 )
			{
				columns = FieldCount( fields );
				keyAt = Column( fields, "key" ); resourceAt = Column( fields, "resource" ); gainAt = Column( fields, "gain" );
				pitchAt = Column( fields, "pitch" ); loopAt = Column( fields, "loop" ); categoryAt = Column( fields, "category" );
				if ( keyAt < 0 || resourceAt < 0 || gainAt < 0 || pitchAt < 0 || loopAt < 0 || categoryAt < 0 ) { Log.Warning( "Audio TSV header rejected" ); return null; }
				continue;
			}
			if ( FieldCount( fields ) != columns ) { Log.Warning( "Audio TSV field count rejected" ); return null; }
			var key = Key( fields[keyAt] );
			var resource = fields[resourceAt].Trim().Replace( '\\', '/' ).ToLowerInvariant();
			var category = fields[categoryAt].Trim();
			var gain = SatelliteAudioCatalog.ReadNumber( fields[gainAt], float.NaN ); var pitch = SatelliteAudioCatalog.ReadNumber( fields[pitchAt], float.NaN );
			var loop = fields[loopAt].Trim().ToLowerInvariant();
			if ( key.Length == 0 || key.Contains( "/" ) || key.Contains( ":" ) || key.Contains( "." ) || category.Length == 0 ||
				!resource.StartsWith( "sounds/satellite_support/" ) || !resource.EndsWith( ".sound" ) || resource.Contains( ".." ) || resource.Contains( ":" ) ||
				!float.IsFinite( gain ) || gain < 0f || gain > 4f || !float.IsFinite( pitch ) || pitch < .25f || pitch > 3f ||
				(loop != "0" && loop != "1" && loop != "false" && loop != "true") || table.Contains( key ) || table.Count >= Capacity ) { Log.Warning( "Audio TSV data row rejected: " + key + " | " + resource + " | " + gain + " | " + pitch + " | " + loop ); return null; }
			var entry = new SatelliteAudioEntry { Key = key, Resource = resource, Category = category, Gain = gain, Pitch = pitch, Loop = loop == "1" || loop == "true" };
			table._keys[table.Count] = key; table._entries[table.Count++] = entry;
		}
		return table.Count > 0 ? table : null;
	}
}

