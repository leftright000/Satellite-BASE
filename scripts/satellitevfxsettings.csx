using System;
using Sandbox;
using Sandbox.UI;

// A client preference. It is never read by the strike scheduler or damage system.
public sealed class SatelliteVfxSettings
{
	private int _quality = -1;
	private static readonly SatelliteVfxSettings State = new();
	private int ReadQuality()
	{
		if ( _quality >= 0 ) return _quality;
		_quality = 2;
		if ( FileSystem.Data.FileExists( "satellite-vfx-quality.txt" ) )
			_quality = (int)MathX.Clamp( FileSystem.Data.ReadAllText( "satellite-vfx-quality.txt" ).ToInt( 2 ), 0, 3 );
		return _quality;
	}
	private int _adaptive = -1;
	public static bool Adaptive()
	{
		if ( State._adaptive < 0 )
			State._adaptive = FileSystem.Data.FileExists( "st-auto-quality.txt" ) && FileSystem.Data.ReadAllText( "st-auto-quality.txt" ) == "1" ? 1 : 0;
		return State._adaptive == 1;
	}
	public static void SetAdaptive( bool value )
	{
		State._adaptive = value ? 1 : 0;
		FileSystem.Data.WriteAllText( "st-auto-quality.txt", value ? "1" : "0" );
		Game.ActiveScene?.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}
	public static int Preferred() => State.ReadQuality();
	public static int GetQuality()
	{
		int q = State.ReadQuality();
		if ( !Adaptive() ) return q;
		var cache = Game.ActiveScene?.Get<SatelliteMapSystem>()?.Cache;
		return cache is null ? q : (int)MathX.Clamp( q - cache.Bias, 0, q );
	}
	public void SetQualityValue( int quality ) => _quality = (int)MathX.Clamp( quality, 0, 3 );
	public static void SetQuality( int quality )
	{
		State.SetQualityValue( quality );
		Game.ActiveScene?.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}
	public static void SaveQuality() => FileSystem.Data.WriteAllText( "satellite-vfx-quality.txt", $"{State.ReadQuality()}" );
}

[Title( "Explosion graphics" ), Group( "Satellite BASE" ), Icon( "auto_awesome" ), Order( 23 )]
public sealed class SatelliteExplosionSettingsPage : UtilityPage
{
	private static readonly string[] Names = new string[] { "Potato", "Low", "Normal", "High" };
	private Sandbox.UI.Button[] _choices;
	private Label _description;
	private int _shownQuality = -1;
	private Sandbox.UI.Button _automatic;

	public override bool IsPageVisible() => true;

	public override void Tick()
	{
		base.Tick();
		if ( ChildrenCount == 0 )
		{
			AddClass( "page" );
			Style.FlexDirection = FlexDirection.Column;
			Style.Overflow = OverflowMode.Scroll;
			Style.PaddingLeft = 18;
			Style.PaddingRight = 18;
			Style.PaddingBottom = 18;
			Style.FontSize = 16;
			var heading = TextRow( "Explosion graphics" );
			heading.Style.FontWeight = 700;
			heading.Parent.Style.MarginTop = 18;
			TextRow( "Choose a quality level for your PC. Saved automatically on this device." );
			_choices = new Sandbox.UI.Button[4];
			for ( var i = 0; i < 4; i++ )
			{
				var quality = i;
				Action select = () =>
				{
					SatelliteVfxSettings.SetQuality( quality );
					SatelliteVfxSettings.SaveQuality();
					RefreshSelection();
				};
				_choices[i] = new Sandbox.UI.Button( Names[i], select );
				AddChild( _choices[i] );
			}
			_automatic = new Sandbox.UI.Button( "", () => { SatelliteVfxSettings.SetAdaptive( !SatelliteVfxSettings.Adaptive() ); RefreshSelection(); } );
			AddChild( _automatic );
			TextRow( "Adaptive mode lowers effects during sustained frame drops and recovers up to your selection." );
			_description = TextRow( "" );
			TextRow( "Also adjusts smoke and gas particles. Damage and blast radius stay the same." );
			for ( var i = 0; i < ChildrenCount; i++ )
			{
				var child = GetChild( i );
				child.Style.FlexShrink = 0;
				child.Style.MinHeight = child is Sandbox.UI.Button ? 36 : 24;
				child.Style.MarginBottom = 8;
			}
			RefreshSelection();
		}
		if ( _shownQuality != SatelliteVfxSettings.Preferred() || _automatic is null ) RefreshSelection();
	}

	private void RefreshSelection()
	{
		_shownQuality = SatelliteVfxSettings.Preferred();
		if ( _automatic is not null ) _automatic.Text = SatelliteVfxSettings.Adaptive() ? "Adaptive effects   ON" : "Adaptive effects   OFF";
		for ( var i = 0; i < 4; i++ )
		{
			_choices[i].Text = Names[i] + (i == _shownQuality ? "  (selected)" : "");
			_choices[i].Style.BackgroundColor = i == _shownQuality ? new Color( .14f, .30f, .40f ) : new Color( .10f, .13f, .17f );
			_choices[i].Style.PaddingLeft = 12;
			_choices[i].Style.PaddingTop = 8;
		}
		_description.Text = _shownQuality switch
		{
			0 => "Potato: coarse smoke volume with minimal detail. No debris, refraction or trails.",
			1 => "Low: smoother smoke volume with fewer particles. No refraction or decorative debris.",
			2 => "Normal: reduced volume detail, particles and trails (default).",
			_ => "High: full volume smoke, debris, refraction and particle detail."
		};
	}

	private Label TextRow( string text )
	{
		var row = AddChild<Panel>();
		row.Style.Overflow = OverflowMode.Visible;
		var label = row.AddChild<Label>();
		label.Style.FlexGrow = 1;
		label.Text = text;
		return label;
	}
}
