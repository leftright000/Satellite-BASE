using Sandbox;
using Sandbox.UI;
using System.Collections.Generic;

// Content API 1.0. Only mounted Sandbox definitions are spawnable. Catalogs contain
// metadata, never code, arbitrary package URLs, or permissions to spawn things.
public sealed class StContent
{
	public const string Version = "1.0";
	private static readonly StContent Shared = new();
	public static StContent Current() => Shared;
	private readonly Dictionary<string, ScriptedEntity> _accepted = new();
	private readonly Dictionary<string, string> _declared = new();
	private readonly List<string> _blocked = new();
	internal readonly List<string> Notices = new();
	internal readonly List<string> Packs = new();
	internal readonly List<string> NativePacks = new();
	private readonly Dictionary<string,int> _nativeCounts = new();
	internal readonly List<string> Sections = new();
	public int Count => _accepted.Count;
	public int Declared => _declared.Count;
	private bool _loaded;
	public int Revision { get; private set; }

	public static string Normalize( string value )
	{
		if ( string.IsNullOrWhiteSpace( value ) ) return "";
		return value.Trim().Trim( '/' ).ToLowerInvariant();
	}
	internal static string Category( string name )
	{
		var key = Normalize( name );
		if ( key == "satellite fire support/ground weapons/armor" ) return "satellite fire support/transport/tanks";
		if ( key == "satellite fire support/ground weapons/grenade launchers" ) return "satellite fire support/ground weapons/machine guns";
		return key;
	}
	internal static bool Within( string key, string section ) => key == section || key.StartsWith( section + "/" );
	internal bool Has( string name )
	{
		var root = Category( name );
		foreach ( var category in Sections ) if ( Within( Category( category ), root ) ) return true;
		return false;
	}
	public bool Contains( ScriptedEntity card ) => card is not null &&
		_accepted.TryGetValue( Normalize( card.ResourcePath ), out var found ) && found == card;
	public bool TryFind( string path, out ScriptedEntity card ) => _accepted.TryGetValue( Normalize( path ), out card );
	public void Ensure() { if ( !_loaded ) Reload(); }
	private void Issue( string text ) { if ( Notices.Count < 80 ) Notices.Add( text ); }

	private void ReadPack( string file, string raw )
	{
		if ( string.IsNullOrWhiteSpace( raw ) || raw.Length > 65536 ) { Issue( file + " - empty or oversized catalog" ); return; }
		var fields = Json.Deserialize<Dictionary<string,string>>( raw );
		if ( fields is null || !fields.TryGetValue( "Id", out var id ) || string.IsNullOrWhiteSpace( id ) ||
			id.Length > 64 || id.Contains( "." ) || id.Contains( "/" ) || id.Contains( "\\" ) ||
			id != Normalize( id ) || file != "data/st_base/" + id + ".json" )
		{ Issue( file + " - invalid catalog ID" ); return; }
		fields.TryGetValue( "Name", out var name );
		fields.TryGetValue( "Author", out var author );
		fields.TryGetValue( "Api", out var api );
		bool valid = api == Version;
		if ( !valid ) Issue( id + " - unsupported API " + api );
		int count = 0;
		foreach ( var pair in fields )
		{
			if ( !pair.Key.StartsWith( "Card." ) ) continue;
			var path = Normalize( pair.Value );
			if ( !(path.StartsWith( id + "/" ) || path.StartsWith( "entity/" + id + "/" )) ||
				!path.EndsWith( ".sent" ) || path.Contains( ".." ) || path.Contains( "\\" ) || pair.Key.Length <= 5 )
			{ Issue( id + " - invalid card " + pair.Key ); continue; }
			if ( _declared.ContainsKey( path ) ) { Issue( id + " - duplicate " + path ); continue; }
			_declared[path] = id;
			if ( !valid ) _blocked.Add( path );
			count++;
		}
		if ( count == 0 ) Issue( id + " - no declared cards" );
		Packs.Add( (name ?? id) + "   /   " + (author ?? "Unknown") + "   /   " + count + " declared" );
	}

	private void Accept( ScriptedEntity entry )
	{
		try
		{
			var key = Category( entry.Category );
			if ( !Within( key, "satellite fire support" ) && !Within( key, "weapon/satellite fire support" ) ) return;
			// Sandbox has already applied visibility and mount requirements.
			var path = Normalize( entry.ResourcePath );
			if ( _blocked.Contains( path ) ) return;
			// Sandbox can keep a ScriptedEntity in memory after its project unmounts.
			// Do not expose a stale spawner when rebuilding the index.
			if ( path.EndsWith( ".sent" ) && !StAsset.Exists( path ) ) return;
			if ( !entry.IsMountAvailable ) { Issue( path + " - missing required mount" ); return; }
			if ( path.Length == 0 || entry.IsError || entry.Prefab is null || entry.Prefab.IsError )
			{ Issue( path + " - missing or invalid prefab" ); return; }
			if ( _accepted.TryGetValue( path, out var existing ) )
			{
				if ( existing != entry ) Issue( "Duplicate mounted card " + path );
				return;
			}
			_accepted[path] = entry;
			// Native cards are authoritative even if this session mounted an older
			// Workshop revision without its optional JSON. Never infer an API version.
			if ( !_declared.ContainsKey( path ) )
			{
				var folder = path.StartsWith( "entity/" ) ? path.Substring( 7 ) : path;
				int slash = folder.IndexOf( '/' );
				if ( slash > 0 && folder.StartsWith( "st_" ) )
				{
					string prefix = folder.Substring( 0, slash );
					_nativeCounts.TryGetValue( prefix, out var count );
					_nativeCounts[prefix] = count + 1;
				}
			}
			var section = entry.Category.Trim().Trim( '/' );
			if ( !Sections.Contains( section ) ) Sections.Add( section );
		}
		catch ( System.Exception ) { Issue( "Unreadable Sandbox entity definition" ); }
	}

	public void Reload()
	{
		_loaded = true;
		_accepted.Clear(); _declared.Clear(); Sections.Clear(); _blocked.Clear(); Notices.Clear(); Packs.Clear();
		_nativeCounts.Clear(); NativePacks.Clear();
		var files = new List<string>();
		try
		{
			foreach ( var f in FileSystem.Mounted.FindFile( "data/st_base", "*.json", false ) )
			{
				string file = f.StartsWith( "data/st_base/" ) ? f : "data/st_base/" + f;
				if ( !files.Contains( file ) ) files.Add( file );
			}
			files.Sort();
		}
		catch ( System.Exception ) { Issue( "Catalog directory unavailable. Using mounted cards." ); }
		foreach ( var file in files )
		{
			try { ReadPack( file, FileSystem.Mounted.ReadAllText( file ) ); }
			catch ( System.Exception ) { Issue( file + " - malformed catalog. Native cards still available." ); }
		}
		// Native Sandbox owns the list and visibility rules. Use the same filter as
		// the grid, with no children, thumbnails or search results retained.
		EntityListLocal probe = null;
		try
		{
			probe = new EntityListLocal { Where = entry => { Accept( entry ); return false; } };
			probe.LanguageChanged();
		}
		catch ( System.Exception ) { Issue( "Sandbox index unavailable. Retry after loading the map." ); }
		finally { if ( probe != null ) probe.Delete( true ); }
		foreach ( var pair in _nativeCounts ) NativePacks.Add( pair.Key + "   /   " + pair.Value + " available" );
		NativePacks.Sort();
		Sections.Sort();
		foreach ( var item in _declared )
			if ( !_accepted.ContainsKey( item.Key ) && !_blocked.Contains( item.Key ) ) Issue( item.Key + " - not available in this session" );
		Revision++;
	}
}

public sealed class StContentDiagnostics : Panel
{
	public StContentDiagnostics()
	{
		Style.FlexDirection = FlexDirection.Column;
		Style.Overflow = OverflowMode.Scroll;
		Style.PaddingLeft = 22;
		Style.PaddingTop = 18;
		Style.FlexGrow = 1;
		Build();
	}
	private void Row( string message, bool warning = false )
	{
		var label = AddChild<Label>();
		label.Style.FlexShrink = 0;
		label.Style.MinHeight = 24;
		label.Style.FontSize = 15;
		label.Style.FontColor = warning ? new Color( 1, .7f, .34f ) : Color.White;
		label.Text = message;
	}
	private void Build()
	{
		var db = StContent.Current();
		db.Ensure();
		Row( $"ST BASE    /    CONTENT API {StContent.Version}" );
		Row( $"{db.Count} available cards    /    {db.Packs.Count} catalogs    /    {db.Notices.Count} notices" );
		var button = new Sandbox.UI.Button( "Refresh mounted content", () => { db.Reload(); DeleteChildren( true ); Build(); } );
		button.Style.MinHeight = 36; button.Style.FlexShrink = 0;
		AddChild( button );
		Row( "Native cards work without a catalog. Enable installed addons in Sandbox before joining." );
		foreach ( var item in db.Packs ) Row( item );
		if ( db.NativePacks.Count > 0 )
		{
			Row( "MOUNTED CARDS WITHOUT CATALOG ENTRIES" );
			foreach ( var group in db.NativePacks ) Row( group );
		}
		foreach ( var item in db.Notices ) Row( item, true );
		Row( "AVAILABLE CATEGORIES" );
		foreach ( var item in db.Sections ) Row( item );
	}
}
