using Sandbox;
using Sandbox.UI;
using System;

// Runtime panel belongs only to an explicitly enabled Audio Debug Studio component.
public sealed class SatelliteAudioStudioPanel : Panel
{
	public SatelliteAudioStudio Studio { get; set; }
	private Label _status, _selection, _flags;
	private Panel _categories, _entries;
	private SliderControl _gain, _pitch;
	private TextEntry _x, _y, _z;
	private int _revision = -1;
	private string _category;
	private bool _built;

	public override void Tick()
	{
		base.Tick();
		if ( !Studio.IsValid() || !Studio.CanRun ) return;
		if ( !_built ) Build();
		if ( _revision != SatelliteAudioCatalog.Revision() || _category != Studio.Category ) BuildBrowser();
		var entry = SatelliteAudioCatalog.Find( Studio.Key );
		_selection.Text = entry is null ? "Select a catalog key" : $"{entry.Key}\n{entry.Resource}\nCatalog gain {entry.Gain:0.##} | pitch {entry.Pitch:0.##} | authored loop {(entry.Loop ? "yes" : "no")}";
		_status.Text = Studio.Status + "\n" + SatelliteAudioCatalog.Status();
		_flags.Text = $"Gain {Studio.Gain:0.##} | Pitch {Studio.Pitch:0.##} | Repeat {(Studio.Loop ? "ON" : "OFF")} | {(Studio.LocalAudition ? "LOCAL" : "SPATIAL")} | Solo {(Studio.Solo ? "ON" : "OFF")}";
	}

	private void Build()
	{
		Style.Position = PositionMode.Absolute; Style.Left = 20; Style.Top = 20;
		Style.Width = 640; Style.Height = Length.Percent( 92 ); Style.Padding = 16;
		Style.FlexDirection = FlexDirection.Column; Style.BackgroundColor = new Color( .025f, .035f, .05f, .97f );
		Style.FontColor = Color.White; Style.FontSize = 15; Style.PointerEvents = PointerEvents.All;
		Caption( this, "AUDIO DEBUG STUDIO  |  developer scene only" );
		_status = Caption( this, "Ready" );
		var actions = Row( this );
		System.Action play = () => { Studio.Action = SatelliteAudioStudioAction.Play; };
		System.Action stop = () => { Studio.Action = SatelliteAudioStudioAction.Stop; };
		System.Action reload = () => { Studio.Action = SatelliteAudioStudioAction.ReloadCatalog; };
		System.Action close = () => { Studio.DeveloperEnabled = false; Studio.Solo = false; };
		AddButton( actions, "Play", play );
		AddButton( actions, "Stop", stop );
		AddButton( actions, "Reload catalog", reload );
		AddButton( actions, "Close", close );
		var toggles = Row( this );
		System.Action repeat = () => { Studio.Loop = !Studio.Loop; };
		System.Action mode = () => { Studio.LocalAudition = !Studio.LocalAudition; };
		System.Action solo = () => { Studio.Solo = !Studio.Solo; };
		AddButton( toggles, "Repeat", repeat );
		AddButton( toggles, "Local / spatial", mode );
		AddButton( toggles, "Solo helper sources", solo );
		_flags = Caption( this, "" );
		Caption( this, "Audition gain and pitch (multiply catalog settings; live while playing)" );
		_gain = AddChild<SliderControl>(); _gain.Min = 0f; _gain.Max = 4f; _gain.Step = .05f;
		System.Action<float> gainChanged = value => { Studio.Gain = value; };
		_gain.Value = Studio.Gain; _gain.ShowTextEntry = true; _gain.OnValueChanged = gainChanged;
		_pitch = AddChild<SliderControl>(); _pitch.Min = .25f; _pitch.Max = 3f; _pitch.Step = .05f;
		System.Action<float> pitchChanged = value => { Studio.Pitch = value; };
		_pitch.Value = Studio.Pitch; _pitch.ShowTextEntry = true; _pitch.OnValueChanged = pitchChanged;
		Caption( this, "Spatial source offset X / Y / Z (world units from this component)" );
		var position = Row( this );
		_x = Entry( position, Studio.SourceOffset.x ); _y = Entry( position, Studio.SourceOffset.y ); _z = Entry( position, Studio.SourceOffset.z );
		System.Action applyPosition = () =>
		{
			var x = SatelliteAudioCatalog.ReadNumber( _x.Text, float.NaN ); var y = SatelliteAudioCatalog.ReadNumber( _y.Text, float.NaN ); var z = SatelliteAudioCatalog.ReadNumber( _z.Text, float.NaN );
			if ( float.IsFinite( x ) && float.IsFinite( y ) && float.IsFinite( z ) ) Studio.SourceOffset = new Vector3( x, y, z );
		};
		AddButton( position, "Apply position", applyPosition );
		var presets = Row( this );
		System.Action savePreset = () => { Studio.Action = SatelliteAudioStudioAction.SavePreset; };
		System.Action loadPreset = () => { Studio.Action = SatelliteAudioStudioAction.LoadPreset; _revision = -1; };
		AddButton( presets, "Save audition preset", savePreset );
		AddButton( presets, "Load preset", loadPreset );
		Caption( this, "TSV routing: audio/satellite_audio.tsv | Solo affects this add-on's shared helper only" );
		_selection = Caption( this, "" );
		_categories = Row( this ); _categories.Style.FlexWrap = Wrap.Wrap;
		_entries = AddChild<Panel>(); _entries.Style.FlexDirection = FlexDirection.Column;
		_entries.Style.Overflow = OverflowMode.Scroll; _entries.Style.FlexGrow = 1; _entries.Style.MinHeight = 80;
		for ( var i = 0; i < ChildrenCount; i++ )
		{
			var child = GetChild( i );
			if ( child != _entries ) { child.Style.FlexShrink = 0; child.Style.MarginBottom = 6; }
		}
		_built = true;
		BuildBrowser();
	}

	private void BuildBrowser()
	{
		var table = SatelliteAudioCatalog.Table();
		_revision = SatelliteAudioCatalog.Revision(); _category = Studio.Category;
		_categories.DeleteChildren( true ); _entries.DeleteChildren( true );
		System.Action all = () => { Studio.Category = "All"; };
		AddButton( _categories, "All", all );
		if ( table is not null ) for ( var i = 0; i < table.Count; i++ )
		{
			var category = table.EntryAt( i ).Category;
			var seen = false;
			for ( var previous = 0; previous < i; previous++ ) if ( table.EntryAt( previous ).Category == category ) { seen = true; break; }
			if ( seen ) continue;
			var selected = category;
			System.Action selectCategory = () => { Studio.Category = selected; };
			AddButton( _categories, category, selectCategory );
		}
		if ( table is null ) return;
		for ( var i = 0; i < table.Count; i++ )
		{
			var entry = table.EntryAt( i );
			if ( Studio.Category != "All" && entry.Category != Studio.Category ) continue;
			var key = entry.Key;
			System.Action selectKey = () => { Studio.Key = key; };
			AddButton( _entries, entry.Key + (entry.Loop ? "  [loop source]" : ""), selectKey );
		}
		_gain.Value = Studio.Gain; _pitch.Value = Studio.Pitch;
		var culture = System.Globalization.CultureInfo.InvariantCulture;
		_x.Text = Studio.SourceOffset.x.ToString( culture ); _y.Text = Studio.SourceOffset.y.ToString( culture ); _z.Text = Studio.SourceOffset.z.ToString( culture );
	}

	private static Label Caption( Panel parent, string text )
	{
		var label = parent.AddChild<Label>(); label.Text = text; label.Style.FlexShrink = 0; return label;
	}
	private static Panel Row( Panel parent )
	{
		var row = parent.AddChild<Panel>(); row.Style.FlexDirection = FlexDirection.Row; row.Style.FlexShrink = 0; return row;
	}
	private static void AddButton( Panel parent, string text, Action callback )
	{
		var button = new Sandbox.UI.Button( text, callback ); parent.AddChild( button );
		button.Style.Padding = 5; button.Style.MarginRight = 5; button.Style.MarginBottom = 3;
		button.Style.BackgroundColor = new Color( .10f, .16f, .22f ); button.Style.FlexShrink = 0;
	}
	private static TextEntry Entry( Panel parent, float value )
	{
		var entry = parent.AddChild<TextEntry>(); entry.Text = value.ToString( System.Globalization.CultureInfo.InvariantCulture ); entry.Style.Width = 100;
		entry.Style.MarginRight = 5; entry.Style.BackgroundColor = new Color( .1f, .13f, .17f ); return entry;
	}
}
