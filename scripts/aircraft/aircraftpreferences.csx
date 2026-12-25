using System;
using Sandbox;
using Sandbox.UI;

public sealed class AircraftPreferences
{
	public static readonly AircraftPreferences Current = new AircraftPreferences();
	private const string FileName = "satellite_aircraft_preferences_v2.txt";
	private const string LegacyPreferences = "satellite_aircraft_preferences_v1.txt";
	private const string LegacyBindings = "satellite_flight_keys.txt";
	// Breen preserves static arrays across hotload. Do not inherit a v1 'loaded'
	// flag or its old default array before the new format has ever been read.
	private static readonly bool[] LoadedGearLayout = new bool[1];
	// Retain slot 24 for compatibility with existing preference files.
	private static readonly bool[] LoadedFlightOverlay = new bool[1];
	private static string SettingName( int index ) => index == 24 ? "chase_overlay" : SettingNames[index];
	private static readonly string[] SettingNames = new string[] { "pitch", "roll", "yaw", "invert_pitch", "invert_roll", "invert_yaw", "deadzone", "smoothing", "difficulty", "mouse_mode", "distance", "fov", "camera_angle", "hud_color", "hud_opacity", "hud_scale", "hud_brightness", "hud", "horizon", "tapes", "compass", "status", "abilities", "cockpit_hud", "chase_hud", "warnings", "armor_fov", "armor_optic", "armor_sensitivity", "armor_zoom_sensitivity" };
	private static float DefaultValue( int i ) => i switch
	{
		26 => 76f, 27 => 24f,
		3 or 4 or 5 or 13 or 20 or 22 => 0f,
		6 => .04f, 7 => .18f, 11 => 80f, 12 => 13f, 14 => .85f, _ => 1f
	};
	private static readonly float[] VehicleValues = new float[30];
	private static readonly string[] AmmoBinding = new string[1];
	public static string ShellKey() { Load(); return AmmoBinding[0]; }
	private static bool ValidShellKey( string key )
	{
		if ( !IsKeyName( key ) ) return false;
		var k = key.ToLowerInvariant();
		return !"|w|a|s|d|e|space|mouse1|mouse2|escape|tab|".Contains( $"|{k}|" );
	}
	public const int ActionCount = 18;
	private static readonly string[] FlightDefaults = new string[] { "R", "W", "S", "A", "D", "Z", "C", "Shift", "Ctrl", "H", "F", "Mouse1", "V", "X", "Alt", "B", "G", "Space" };
	private static readonly string[] Keys = new string[ActionCount];
	public float PitchSensitivity => Get( 0 );
	public float RollSensitivity => Get( 1 );
	public float YawSensitivity => Get( 2 );
	public bool InvertPitch => Get( 3 ) > .5f;
	public bool InvertRoll => Get( 4 ) > .5f;
	public bool InvertYaw => Get( 5 ) > .5f;
	public float Deadzone => Get( 6 );
	public float Smoothing => Get( 7 );
	public AircraftDifficulty Difficulty => (AircraftDifficulty)(int)Get( 8 );
	public int MouseMode => (int)Get( 9 );
	public float CameraDistance => Get( 10 );
	public float CameraFov => Get( 11 );
	public float CameraAngle => Get( 12 );
	public int HudColor => (int)Get( 13 );
	public float HudOpacity => Get( 14 );
	public float HudScale => Get( 15 );
	public float HudBrightness => Get( 16 );
	// Compatibility alias: a stale hidden global HUD flag must not override the visible toggle.
	public bool HudEnabled => CockpitHud;
	public bool Horizon => Get( 18 ) > .5f;
	public bool Tapes => Get( 19 ) > .5f;
	public bool Compass => Get( 20 ) > .5f;
	public bool Status => Get( 21 ) > .5f;
	public bool Abilities => Get( 22 ) > .5f;
	public bool CockpitHud => Get( 23 ) > .5f;
	public bool WarningSounds => Get( 25 ) > .5f;

	public static float Get( int index ) { Load(); return VehicleValues[index]; }
	public static void Set( int index, float value )
	{
		Load();
		if ( index < 0 || index >= 30 || !float.IsFinite( value ) ) return;
		VehicleValues[index] = Clamp( index, value );
		Save();
	}

	private static float Clamp( int index, float value ) => index switch
	{
		0 or 1 or 2 or 28 or 29 => MathX.Clamp( value, .1f, 3f ),
		6 => MathX.Clamp( value, 0f, .4f ),
		7 => MathX.Clamp( value, .02f, 1f ),
		8 or 13 => MathX.Clamp( (int)value, 0, 2 ),
		9 => MathX.Clamp( (int)value, 0, 1 ),
		10 => MathX.Clamp( value, .5f, 2.5f ),
		27 => MathX.Clamp( value, 12f, 48f ),
		11 or 26 => MathX.Clamp( value, 55f, 110f ),
		12 => MathX.Clamp( value, -5f, 35f ),
		14 => MathX.Clamp( value, .15f, 1f ),
		15 => MathX.Clamp( value, .65f, 1.4f ),
		16 => MathX.Clamp( value, .3f, 1.5f ),
		_ => value >= .5f ? 1f : 0f
	};

	private static void Load()
	{
		if ( LoadedGearLayout[0] && LoadedFlightOverlay[0] && AmmoBinding[0] is not null ) return;
		AmmoBinding[0] = "F";
		LoadedGearLayout[0] = true;
		LoadedFlightOverlay[0] = true;
		for ( var i = 0; i < 30; i++ ) VehicleValues[i] = DefaultValue( i );
		var legacy = !FileSystem.Data.FileExists( FileName );
		var source = legacy ? LegacyPreferences : FileName;
		var currentLayout = false;
		var savedKeys = new string[ActionCount];
		if ( legacy && FileSystem.Data.FileExists( LegacyBindings ) )
		{
			var index = 0;
			foreach ( var line in FileSystem.Data.ReadAllText( LegacyBindings ).Split( '\n' ) )
			{
				if ( index >= 14 ) break;
				savedKeys[index] = line.Trim();
				index++;
			}
		}
		if ( FileSystem.Data.FileExists( source ) ) foreach ( var line in FileSystem.Data.ReadAllText( source ).Split( '\n' ) )
		{
			var separator = line.IndexOf( '=' );
			if ( separator <= 0 || separator >= line.Length - 1 ) continue;
			var name = line.Substring( 0, separator ).Trim();
			var value = line.Substring( separator + 1 ).Trim();
			if ( name == "gear_layout" && value == "2" ) currentLayout = true;
			if ( name == "armor_ammo" && ValidShellKey( value ) ) AmmoBinding[0] = value;
			var number = ParseSetting( value );
			for ( var i = 0; i < 30; i++ )
				if ( name == SettingName( i ) && float.IsFinite( number ) && (!legacy || (i != 9 && (i <= 12 || i == 25))) ) VehicleValues[i] = Clamp( i, number );
			for ( var i = legacy ? 14 : 0; i < ActionCount; i++ )
				if ( name == $"key{(legacy ? i - 14 : i)}" ) savedKeys[i] = value;
		}
		// Keep the first valid claimant; repair malformed/duplicate assignments using
		// an unused default. Reserve all valid custom keys before filling the holes.
		for ( var i = 0; i < ActionCount; i++ ) Keys[i] = null;
		for ( var i = 0; i < ActionCount; i++ )
			if ( IsKeyName( savedKeys[i] ) && KeyOwner( savedKeys[i] ) < 0 ) Keys[i] = savedKeys[i];
		// Upgrade the previous default pair only when Shift is free.
		// A later manual rebind back to Space/L must survive a restart.
		if ( !currentLayout && KeyOwner( "Space" ) == 7 && (Keys[17] is null || KeyOwner( "L" ) == 17) && KeyOwner( "Shift" ) < 0 )
		{
			Keys[7] = FlightDefaults[7];
			Keys[17] = FlightDefaults[17];
		}
		for ( var i = 0; i < ActionCount; i++ )
		{
			if ( Keys[i] is not null ) continue;
			if ( KeyOwner( FlightDefaults[i] ) < 0 ) Keys[i] = FlightDefaults[i];
			else for ( var j = 0; j < ActionCount; j++ ) if ( KeyOwner( FlightDefaults[j] ) < 0 ) { Keys[i] = FlightDefaults[j]; break; }
		}
		if ( legacy && (FileSystem.Data.FileExists( source ) || FileSystem.Data.FileExists( LegacyBindings )) ) Save();
	}

	private static float ParseSetting( string text )
	{
		if ( text.Length == 0 || text.Length > 24 ) return float.NaN;
		var number = 0f;
		var fraction = 1f;
		var decimalPoint = false;
		var negative = text[0] == '-';
		var digits = 0;
		for ( var i = negative ? 1 : 0; i < text.Length; i++ )
		{
			var character = text[i];
			if ( character == '.' || character == ',' )
			{
				if ( decimalPoint ) return float.NaN;
				decimalPoint = true;
				continue;
			}
			var digit = "0123456789".IndexOf( character );
			if ( digit < 0 ) return float.NaN;
			digits++;
			if ( decimalPoint ) { fraction *= .1f; number += digit * fraction; }
			else number = number * 10f + digit;
		}
		return digits == 0 ? float.NaN : negative ? -number : number;
	}

	private static void Save()
	{
		var lines = new string[32 + ActionCount];
		lines[31 + ActionCount] = "armor_ammo=" + AmmoBinding[0];
		lines[30 + ActionCount] = "gear_layout=2";
		for ( var i = 0; i < 30; i++ ) lines[i] = SettingName( i ) + "=" + VehicleValues[i].ToString().Replace( ',', '.' );
		for ( var i = 0; i < ActionCount; i++ ) lines[30 + i] = $"key{i}={Keys[i]}";
		FileSystem.Data.WriteAllText( FileName, string.Join( "\n", lines ) );
	}

	// Captions should update on hotload; only the actual bindings are cached.
	public static string ActionName( int action ) => action switch
	{
		-1 => "Cycle shell", 0 => "Engine",
		1 => "Throttle up / climb", 2 => "Throttle down / descend", 3 => "Roll left", 4 => "Roll right", 5 => "Yaw left", 6 => "Yaw right",
		7 => "Level aircraft", 8 => "Jet afterburner (hold)", 9 => "Helicopter hover assist",
		10 => "Next weapon", 11 => "Fire", 12 => "Chase / cockpit", 13 => "Exit seat", 14 => "Free look", 15 => "Next seat", 16 => "Door", 17 => "Landing gear",
		_ => throw new IndexOutOfRangeException()
	};
	public static string Key( int action ) { Load(); return Keys[action]; }
	public const string NamedKeys = "|space|tab|enter|backspace|shift|ctrl|alt|capslock|escape|uparrow|downarrow|leftarrow|rightarrow|home|end|insert|delete|pageup|pagedown|mouse1|mouse2|mouse3|mouse4|mouse5|f1|f2|f3|f4|f5|f6|f7|f8|f9|f10|f11|f12|";
	private static bool IsKeyName( string key )
	{
		if ( key is null || key.Length == 0 || key.Length > 24 ) return false;
		var lower = key.ToLowerInvariant();
		if ( lower.Length == 1 ) return "abcdefghijklmnopqrstuvwxyz0-=[]\\;',./`".Contains( lower );
		return !lower.Contains( "|" ) && NamedKeys.Contains( $"|{lower}|" );
	}
	private static int KeyOwner( string key )
	{
		for ( var i = 0; i < ActionCount; i++ ) if ( string.Equals( Keys[i], key, StringComparison.OrdinalIgnoreCase ) ) return i;
		return -1;
	}
	private static string ControllerAction( int action ) => action switch
	{
		0 => "Reload", 1 => "Jump", 2 => "Duck", 8 => "Run", 9 => "Flashlight", 10 => "SlotNext", 11 => "attack1",
		12 => "View", 13 => "Use", 14 => "attack2", 15 => "SlotPrev", 16 => "Undo", _ => ""
	};
	public static bool Down( int action ) => Input.Keyboard.Down( Key( action ) ) ||
		(Input.UsingController && ControllerAction( action ) != "" && Input.Down( ControllerAction( action ) ));
	public static bool Pressed( int action ) => Input.Keyboard.Pressed( Key( action ) ) ||
		(Input.UsingController && ControllerAction( action ) != "" && Input.Pressed( ControllerAction( action ) ));
	public static string DisplayKey( int action ) => Input.UsingController && ControllerAction( action ) != "" ?
		Input.GetButtonOrigin( ControllerAction( action ) ) ?? ControllerAction( action ) : Key( action );
	public static bool Bind( int action, string key )
	{
		Load();
		if ( action == -1 )
		{
			if ( !ValidShellKey( key ) ) return false;
			AmmoBinding[0] = key;
			Save();
			return true;
		}
		if ( action < 0 || action >= ActionCount || !IsKeyName( key ) ) return false;
		var owner = KeyOwner( key );
		if ( owner >= 0 ) Keys[owner] = Keys[action];
		Keys[action] = key;
		Save();
		return true;
	}

	public static void ResetSection( int section )
	{
		Load();
		if ( section == 5 )
		{
			AmmoBinding[0] = "F";
			for ( int i = 26; i < 30; i++ ) VehicleValues[i] = DefaultValue( i );
		}
		else if ( section == 1 )
		{
			for ( var i = 0; i < ActionCount; i++ ) Keys[i] = FlightDefaults[i];
		}
		else
		{
			var first = section switch { 0 => 8, 2 => 0, 3 => 10, 4 => 23, _ => -1 };
			if ( first < 0 ) return;
			var last = section switch { 0 => 9, 2 => 7, 3 => 12, _ => 25 };
			for ( var i = first; i <= last; i++ ) VehicleValues[i] = DefaultValue( i );
		}
		Save();
	}

	public static void Reset()
	{
		Load();
		AmmoBinding[0] = "F";
		for ( var i = 0; i < 30; i++ ) VehicleValues[i] = DefaultValue( i );
		for ( var i = 0; i < ActionCount; i++ ) Keys[i] = FlightDefaults[i];
		Save();
	}
}

[Title( "Air controls" ), Group( "Satellite BASE" ), Icon( "flight" ), Order( 22 )]
public sealed class AircraftPreferencesPage : UtilityPage
{
	private Color Accent => new Color( .35f, .90f, .82f );
	private Color Ink => new Color( .91f, .95f, .98f );
	private Color Muted => new Color( .69f, .78f, .84f );
	private Color Surface => new Color( .12f, .18f, .23f );
	private Color Selected => new Color( .07f, .32f, .33f );
	private int _section;
	private bool _built, _wide;
	private Panel _body;
	private TextEntry _binding;
	private bool _capture;

	public override bool IsPageVisible() => true;

	public override void OnHotloaded()
	{
		base.OnHotloaded();
		_built = false;
	}

	public override void Tick()
	{
		base.Tick();
		var wide = Box.Rect.Width * ScaleFromScreen >= 700;
		if ( !_built || ChildrenCount == 0 || wide != _wide )
		{
			_wide = wide;
			BuildPage();
		}
		if ( _capture && Mouse.Visible ) CaptureKey();
	}

	private void BuildPage()
	{
		DeleteChildren( true );
		_capture = false;
		_binding = null;
		AddClass( "page" );
		Style.FlexDirection = FlexDirection.Column;
		Style.FlexGrow = 1;
		Style.Padding = 14;
		Style.BackgroundColor = new Color( .045f, .075f, .10f );
		Style.FontSize = 17;
		Style.FontColor = Ink;
		var title = Row( this );
		var icon = title.AddChild<IconPanel>();
		icon.Text = _section == 5 ? "shield" : "flight"; icon.Style.FontSize = 24; icon.Style.FontColor = Accent; icon.Style.MarginRight = 8;
		Caption( title, _section == 5 ? "Tank controls" : "Flight controls", 23, Ink ).Style.FontWeight = 700;
		title.Style.MarginBottom = 10;
		var nav = Row( this );
		nav.Style.MarginBottom = 12;
		var sections = new string[] { "Flight", "Keys", "Handling", "Camera", "HUD", "Tanks" };
		for ( var i = 0; i < sections.Length; i++ )
		{
			var section = i;
			Action select = () => { _section = section; BuildPage(); };
			var button = Control( nav, sections[i], select );
			button.Style.FlexGrow = 1;
			button.Style.Padding = 4;
			if ( i > 0 ) button.Style.MarginLeft = 4;
			if ( i != _section ) continue;
			button.Style.BackgroundColor = Selected;
			button.Style.BorderColor = Accent;
			button.Style.BorderBottomWidth = 2;
		}

		// Only the section scrolls; keep navigation available at the bottom of long key lists.
		_body = AddChild<Panel>();
		_body.Style.FlexDirection = FlexDirection.Column;
		_body.Style.Overflow = OverflowMode.Scroll;
		_body.Style.FlexGrow = 1;
		_body.Style.MinHeight = 100;
		if ( _section == 0 ) Flight();
		else if ( _section == 1 ) Bindings();
		else if ( _section == 2 ) Handling();
		else if ( _section == 3 ) CameraSettings();
		else if ( _section == 5 ) ArmorSettings();
		else HudSettings();

		var footer = Row( this );
		footer.Style.MarginTop = 8;
		footer.Style.JustifyContent = Justify.SpaceBetween;
		Action resetSection = () => { AircraftPreferences.ResetSection( _section ); BuildPage(); };
		Action restoreDefaults = () => { AircraftPreferences.Reset(); BuildPage(); };
		Control( footer, "Reset section", resetSection );
		Control( footer, "Restore all defaults", restoreDefaults ).Style.FontColor = Muted;
		_built = true;
	}

	public AircraftPreferencesPage ForTanks() { _section = 5; return this; }

	private void ArmorSettings()
	{
		var optics = GroupPanel( _body, "View" );
		Slider( optics, "Field of view", 26, 55f, 110f, 1f, "°" );
		Slider( optics, "Optics FOV", 27, 12f, 48f, 1f, "°" );
		Slider( optics, "Sensitivity", 28, .1f, 3f, .05f, "×" );
		Slider( optics, "Aim sensitivity", 29, .1f, 3f, .05f, "×" );
		var binding = GroupPanel( _body, "Ammunition" );
		var tip = Hint( binding, "Standard   /   Smoke   /   Armor piercing   /   Incendiary" );
		Action change = () => EditBinding( -1, tip );
		Badge( Control( binding, "Cycle shell", change ), AircraftPreferences.ShellKey(), true );
		Hint( binding, "1  Driver & cannon     2  Machine gun     3  Crew" );
		Hint( binding, "Hold RMB for optics. LMB fires. Space brakes. E exits." );
	}

	private void Flight()
	{
		var mode = GroupPanel( _body, "Flight mode" );
		Choice( mode, "Difficulty", 8, new string[] { "Arcade", "Realistic", "Hardcore" } );
		Choice( mode, "Mouse control", 9, new string[] { "Off", "Pitch & yaw" } );
		var guide = GroupPanel( _body, "Quick start" );
		Hint( guide, $"[{Key( 17 )}] Landing gear after lift-off (Ka-27M fixed)     [{Key( 16 )}] Door" );
		Hint( guide, $"[{Key( 0 )}] Toggle engine     [{Key( 7 )}] Hold to level     [{Key( 14 )}] Hold to look around" );
		Hint( guide, $"[{Key( 3 )}] / [{Key( 4 )}] Bank left / right     [{Key( 5 )}] / [{Key( 6 )}] Turn the nose left / right" );
		var pair = Columns();
		var plane = GroupPanel( pair, "Airplanes" );
		Hint( plane, $"Hold [{Key( 1 )}] to accelerate. Move the mouse up to lift the nose at takeoff speed." );
		Hint( plane, $"Hold [{Key( 8 )}] for jet afterburner (AB). Uses more fuel. Release to keep full dry power." );
		Hint( plane, $"Hold [{Key( 2 )}] to reduce throttle or brake. Move the mouse down to descend." );
		var rotor = GroupPanel( pair, "Helicopters" );
		Hint( rotor, $"Hold [{Key( 1 )}] to lift off or climb. Hold [{Key( 2 )}] to descend and land." );
		Hint( rotor, $"[{Key( 9 )}] Toggle hover assist in Arcade or Realistic to reduce drift." );
	}

	private void Handling()
	{
		var pair = Columns();
		var axes = GroupPanel( pair, "Sensitivity" );
		Slider( axes, "Pitch", 0, .1f, 3f, .05f, "×" );
		Slider( axes, "Roll", 1, .1f, 3f, .05f, "×" );
		Slider( axes, "Yaw", 2, .1f, 3f, .05f, "×" );
		var invert = GroupPanel( pair, "Axis direction" );
		Choice( invert, "Invert pitch", 3 );
		Choice( invert, "Invert roll", 4 );
		Choice( invert, "Invert yaw", 5 );
		var response = GroupPanel( _body, "Input response" );
		Slider( response, "Axis deadzone", 6, 0f, .4f, .01f, "" );
		Slider( response, "Smoothing", 7, .02f, 1f, .01f, " s" );
		Hint( response, "Increase deadzone to ignore stick drift. Lower smoothing for quicker turns." );
	}

	private void CameraSettings()
	{
		var camera = GroupPanel( _body, "Camera position" );
		Slider( camera, "Chase distance", 10, .5f, 2.5f, .05f, "×" );
		Slider( camera, "Field of view", 11, 55f, 110f, 1f, "°" );
		Slider( camera, "Chase elevation", 12, -5f, 35f, 1f, "°" );
		var views = GroupPanel( _body, "View controls" );
		Hint( views, $"[{Key( 12 )}] Switch between chase and cockpit views." );
		Hint( views, $"Hold [{Key( 14 )}] to look around. Release to center the view." );
	}

	private void HudSettings()
	{
		var hud = GroupPanel( _body, "Flight display" );
		Choice( hud, "Cockpit HUD", 23 );
		Hint( hud, $"[{Key( 12 )}] Switch views. The HUD appears only in the cockpit." );
		var alerts = GroupPanel( _body, "Audio alerts" );
		Choice( alerts, "Warning sounds", 25 );
	}

	private static string Key( int action )
	{
		var key = AircraftPreferences.Key( action );
		return string.Equals( key, "Ctrl", StringComparison.OrdinalIgnoreCase ) ? "Left Ctrl" : key;
	}

	private void Bindings()
	{
		var tip = Hint( _body, "Keys 1-9 select seats. Assigning a key already in use swaps the two bindings." );
		tip.Parent.Style.MarginBottom = 8;
		var pair = Columns();
		var axes = GroupPanel( pair, "Flight" );
		var other = GroupPanel( pair, "Systems & seats" );
		for ( var i = 0; i < AircraftPreferences.ActionCount; i++ )
		{
			var index = i;
			Action select = () => EditBinding( index, tip );
			var row = Control( i > 0 && i < 10 ? axes : other, AircraftPreferences.ActionName( i ), select );
			Badge( row, Key( i ), true );
		}
	}

	private void EditBinding( int index, Label tip )
	{
		if ( _binding is not null ) _binding.Parent.Delete( true );
		var name = AircraftPreferences.ActionName( index );
		tip.Text = $"{name}: press a key or type a key name below.";
		var editor = Row( tip.Parent );
		tip.Parent.Style.FlexDirection = FlexDirection.Column;
		editor.Style.Width = Length.Percent( 100 );
		editor.Style.MarginTop = 6;
		_binding = editor.AddChild<TextEntry>();
		_binding.Text = "";
		_binding.Placeholder = "Key name, e.g. Space or Mouse1";
		_binding.Style.FlexGrow = 1;
		_binding.Style.BackgroundColor = Surface;
		_binding.Style.MarginRight = 6;
		_binding.Style.Height = 36;
		_capture = true;
		Action apply = () =>
		{
			var key = (_binding.Text ?? "").Trim();
			if ( key != "" && AircraftPreferences.Bind( index, key ) ) BuildPage();
			else tip.Text = index == -1 ? "Choose a free letter or function key." : $"{name}: enter a valid key, e.g. W, Space or Mouse1.";
		};
		Action cancel = () => BuildPage();
		Control( editor, "Apply binding", apply ).Style.BackgroundColor = Selected;
		Control( editor, "Cancel", cancel ).Style.MarginLeft = 6;
		if ( _body.Box.Rect.Height > 0 ) _body.ScrollTo( Vector2.Zero );
	}

	private void CaptureKey()
	{
		// The text box remains usable when menu input suppresses raw keyboard events.
		// Never bind a click on Apply/Cancel or save a key without confirmation.
		if ( _binding.HasHovered || (_binding.Text ?? "") != "" ) { _capture = false; return; }
		const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0-=[]\\;',./`";
		for ( var i = 0; i < letters.Length; i++ )
		{
			var key = letters.Substring( i, 1 );
			if ( !Input.Keyboard.Pressed( key ) ) continue;
			_binding.Text = key; _capture = false; return;
		}
		foreach ( var key in AircraftPreferences.NamedKeys.Split( '|' ) )
		{
			if ( key.Length == 0 || key == "mouse1" || key == "escape" || !Input.Keyboard.Pressed( key ) ) continue;
			_binding.Text = key; _capture = false; return;
		}
	}

	private Panel Columns()
	{
		if ( !_wide ) return _body;
		var pair = Row( _body );
		pair.Style.JustifyContent = Justify.SpaceBetween;
		pair.Style.AlignItems = Align.Stretch;
		return pair;
	}

	private Panel GroupPanel( Panel parent, string title )
	{
		var group = parent.AddChild<Panel>();
		group.Style.FlexDirection = FlexDirection.Column;
		group.Style.FlexShrink = 0;
		if ( parent != _body ) group.Style.Width = Length.Percent( 49.4f );
		group.Style.Padding = 12;
		group.Style.MarginBottom = 10;
		group.Style.BackgroundColor = new Color( .083f, .13f, .17f );
		Round( group );
		var titleRow = Row( group );
		Caption( titleRow, title, 18, Accent ).Style.FontWeight = 700;
		titleRow.Style.MarginBottom = 6;
		return group;
	}

	private static Panel Row( Panel parent )
	{
		var row = parent.AddChild<Panel>();
		row.Style.FlexDirection = FlexDirection.Row;
		row.Style.AlignItems = Align.Center;
		row.Style.FlexShrink = 0;
		row.Style.Overflow = OverflowMode.Visible;
		return row;
	}

	private static void Round( Panel panel )
	{
		panel.Style.BorderTopLeftRadius = 6; panel.Style.BorderTopRightRadius = 6;
		panel.Style.BorderBottomLeftRadius = 6; panel.Style.BorderBottomRightRadius = 6;
	}

	private static Label Caption( Panel parent, string text, int size, Color color )
	{
		var label = parent.AddChild<Label>();
		label.Text = text; label.Style.FontSize = size; label.Style.FontColor = color;
		label.Style.PointerEvents = PointerEvents.None;
		return label;
	}

	private Label Hint( Panel parent, string text )
	{
		var label = Caption( Row( parent ), text, 16, Muted );
		label.Style.Width = Length.Percent( 100 );
		label.Style.MarginTop = 4;
		return label;
	}

	private Sandbox.UI.Button Control( Panel parent, string name, Action click )
	{
		var button = new Sandbox.UI.Button( name, click );
		parent.AddChild( button );
		button.Style.AlignItems = Align.Center;
		button.Style.JustifyContent = Justify.Center;
		button.Style.BackgroundColor = Surface;
		button.Style.FontColor = Ink;
		button.Style.FontSize = 16;
		button.Style.FontWeight = 600;
		button.Style.MinHeight = 36;
		button.Style.PaddingLeft = 10; button.Style.PaddingRight = 10;
		Round( button );
		return button;
	}

	private void Badge( Panel button, string value, bool active )
	{
		button.Style.JustifyContent = Justify.SpaceBetween;
		button.Style.MarginTop = 4;
		var badge = Caption( button, value, 16, active ? Accent : Muted );
		badge.Style.MinWidth = 60;
		badge.Style.TextAlign = TextAlign.Center;
		badge.Style.PaddingLeft = 8; badge.Style.PaddingRight = 8;
		badge.Style.PaddingTop = 3; badge.Style.PaddingBottom = 3;
		badge.Style.BackgroundColor = active ? Selected : new Color( .07f, .10f, .14f );
		Round( badge );
	}

	private void Choice( Panel parent, string text, int index, string[] options = null )
	{
		var current = (int)AircraftPreferences.Get( index );
		var count = index == 8 ? 3 : 2;
		Action cycle = () =>
		{
			AircraftPreferences.Set( index, (current + 1) % count );
			BuildPage();
		};
		var value = options is null ? (current == 1 ? "ON" : "OFF") : options[current] + "  ›";
		Badge( Control( parent, text, cycle ), value, options is not null || current == 1 );
	}

	private void Slider( Panel parent, string text, int index, float min, float max, float step, string unit )
	{
		var row = Row( parent );
		row.Style.JustifyContent = Justify.SpaceBetween;
		Caption( row, text, 16, Ink );
		var valueLabel = Caption( row, AircraftPreferences.Get( index ).ToString( "0.##" ) + unit, 16, Accent );
		var slider = parent.AddChild<SliderControl>();
		slider.Style.MinHeight = 30;
		slider.Min = min; slider.Max = max; slider.Step = step; slider.ShowTextEntry = false;
		slider.Value = AircraftPreferences.Get( index );
		slider.OnValueChanged = value =>
		{
			AircraftPreferences.Set( index, value );
			valueLabel.Text = AircraftPreferences.Get( index ).ToString( "0.##" ) + unit;
		};
	}
}



