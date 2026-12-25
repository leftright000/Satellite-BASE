using Sandbox;
using System;

/// <summary>First-person tablet motion. Attach to a camera child and call Open/Close locally.</summary>
[Title( "Tactical Tablet Animation" ), Icon( "tablet" )]
public sealed class TacticalTabletAnimation : Component
{
	[Property, Group( "Timing" )] public float Duration { get; set; } = 0.45f;
	[Property, Group( "Timing" )] public float ScreenOnTime { get; set; } = 0.25f;
	[Property, Group( "Timing" )] public float ScreenExpandTime { get; set; } = 0.1f;
	[Property, Group( "Pose" )] public Vector3 HiddenPosition { get; set; } = new Vector3( 9f, 9f, -18f );
	[Property, Group( "Pose" )] public Angles HiddenAngles { get; set; } = new Angles( 55f, -30f, -40f );
	[Property, Group( "Pose" )] public Vector3 OpenPosition { get; set; } = new Vector3( 13f, 0f, -4f );
	[Property, Group( "Pose" )] public Angles OpenAngles { get; set; } = new Angles( 8f, 180f, 0f );
	[Property, Group( "Motion" )] public Vector3 ArcOffset { get; set; } = new Vector3( 0f, 0f, 2f );
	[Property, Group( "Motion" )] public Vector3 OvershootOffset { get; set; } = new Vector3( -0.5f, 0f, 0.4f );
	[Property, Group( "Motion" )] public Angles OvershootAngles { get; set; } = new Angles( -3f, 0f, 0f );
	[Property, Group( "Motion" )] public float IdleAmplitude { get; set; } = 0.08f;
	[Property, Group( "Motion" )] public float IdleSpeed { get; set; } = 1.6f;
	[Property, Group( "Display" )] public GameObject DisplayObject { get; set; }
	[Property, Group( "Display" )] public bool ScreenFlash { get; set; } = true;
	[Property, Group( "Audio" )] public SoundEvent OpenSound { get; set; }
	public string FallbackSound { get; set; }
	// Weapon viewmodels are positioned by OnCameraSetup, so expose the evaluated pose
	// without also writing their transform from OnUpdate.
	public bool ExternalPose { get; set; }
	public Vector3 PosePosition { get; private set; }
	public Rotation PoseRotation { get; private set; }
	public GameObject Lid { get; set; }

	private float _progress;
	private bool _targetOpen;
	private bool _initialized;
	private Sandbox.WorldPanel _display;
	private GameObject _boundDisplay;
	private Vector3 _displayScale;
	private Vector3 _tabletScale;
	private SoundHandle _lidAudio;
	private SoundHandle _screenAudio;
	private bool _screenCuePlayed;

	protected override void OnStart() => Initialize();

	private void Initialize()
	{
		if ( _initialized ) return;
		_initialized = true;
		_tabletScale = GameObject.LocalScale;
		ApplyPose();
	}

	public void Open()
	{
		Initialize();
		if ( _targetOpen ) return;
		_targetOpen = true;
		_screenCuePlayed = false;
		PlayLidAudio( true );
	}

	public void Close()
	{
		Initialize();
		if ( !_targetOpen ) return;
		_targetOpen = false;
		PlayLidAudio( false );
	}

	private void PlayLidAudio( bool opening )
	{
		StopLidAudio();
		try
		{
			_lidAudio = SatelliteSpatialAudio.PlayLocal( opening ? "tablet_open" : "tablet_close" );
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support could not play the lid sound: {exception.Message}" );
		}
		if ( !opening || _lidAudio is not null ) return;
		try
		{
			_lidAudio = OpenSound is not null ? Sound.Play( OpenSound ) :
				FallbackSound is not null && FallbackSound != "" ? Sound.Play( FallbackSound ) : null;
		}
		catch ( Exception exception ) { Log.Warning( $"Satellite support could not play the fallback lid sound: {exception.Message}" ); }
	}

	private void StopLidAudio()
	{
		_lidAudio?.Stop( 0.04f );
		_lidAudio = null;
		_screenAudio?.Stop( 0.04f );
		_screenAudio = null;
	}

	protected override void OnDisabled() { StopLidAudio(); _targetOpen = false; }
	protected override void OnDestroy() { StopLidAudio(); _targetOpen = false; }

	protected override void OnUpdate()
	{
		Initialize();
		var duration = Duration > 0.001f ? Duration : 0.001f;
		var step = Time.Delta / duration;
		_progress = MathX.Clamp( _progress + (_targetOpen ? step : -step), 0f, 1f );
		ApplyPose();
	}

	private void ApplyPose()
	{
		// Phase boundaries retain the requested 0.25 / 0.35 / 0.45 proportions.
		const float turnEnd = 0.25f / 0.45f;
		const float overshootEnd = 0.35f / 0.45f;
		var hiddenRotation = HiddenAngles.ToRotation();
		var openRotation = OpenAngles.ToRotation();
		var overshootRotation = openRotation * OvershootAngles.ToRotation();
		Vector3 position;
		Rotation rotation;
		if ( _progress < turnEnd )
		{
			var t = _progress / turnEnd;
			var ease = 1f - (1f - t) * (1f - t) * (1f - t);
			position = Vector3.Lerp( HiddenPosition, OpenPosition, ease ) + ArcOffset * (4f * t * (1f - t));
			rotation = Rotation.Slerp( hiddenRotation, openRotation, ease ) * Rotation.FromRoll( -8f * 4f * t * (1f - t) );
		}
		else if ( _progress < overshootEnd )
		{
			var t = (_progress - turnEnd) / (overshootEnd - turnEnd);
			var ease = t * t * (3f - 2f * t);
			position = OpenPosition + OvershootOffset * ease;
			rotation = Rotation.Slerp( openRotation, overshootRotation, ease );
		}
		else
		{
			var t = (_progress - overshootEnd) / (1f - overshootEnd);
			// One small rebound, with an envelope that reaches exactly zero at the end.
			var spring = (1f - t) * (1f - t) * WaveCos( t * 5f );
			position = OpenPosition + OvershootOffset * spring;
			rotation = Rotation.Slerp( openRotation, overshootRotation, spring, false );
		}
		if ( _progress >= 1f && _targetOpen )
			position += Vector3.Up * (WaveSin( Time.Now * IdleSpeed ) * IdleAmplitude);
		PosePosition = position;
		PoseRotation = rotation;
		if ( Lid.IsValid() )
		{
			var lid = MathX.Clamp( (_progress - 0.16f) / 0.61f, 0f, 1f );
			lid = lid * lid * (3f - 2f * lid);
			Lid.LocalRotation = Rotation.FromPitch( -90f * (1f - lid) );
		}
		if ( !ExternalPose )
		{
			GameObject.LocalPosition = position;
			GameObject.LocalRotation = rotation;
			GameObject.LocalScale = _tabletScale;
		}
		UpdateDisplay();
	}

	// Breen scripts in this project do not expose System.MathF at runtime.
	internal static float WaveSin( float value ) => (Rotation.FromYaw( value * 57.29578f ) * Vector3.Forward).y;
	internal static float WaveCos( float value ) => (Rotation.FromYaw( value * 57.29578f ) * Vector3.Forward).x;

	private void UpdateDisplay()
	{
		var screen = DisplayObject;
		if ( !screen.IsValid() && Lid.IsValid() )
		{
			screen = _boundDisplay.IsValid() && _boundDisplay.Parent == Lid
				? _boundDisplay
				: Lid.GetComponentInChildren<Sandbox.WorldPanel>( true )?.GameObject;
		}
		if ( _boundDisplay != screen )
		{
			_boundDisplay = screen;
			_display = _boundDisplay.IsValid() ? _boundDisplay.GetComponent<Sandbox.WorldPanel>( true ) : null;
			if ( _display.IsValid() ) _displayScale = _boundDisplay.LocalScale;
		}
		if ( !_display.IsValid() || !_boundDisplay.Enabled ) return;
		var duration = Duration > 0.001f ? Duration : 0.001f;
		var elapsed = _progress * duration;
		if ( _targetOpen && !_screenCuePlayed && elapsed >= ScreenOnTime )
		{
			_screenCuePlayed = true;
			try { _screenAudio = SatelliteSpatialAudio.PlayLocal( "ui_confirm", .24f ); }
			catch ( Exception exception ) { Log.Warning( $"Satellite support could not play the screen sound: {exception.Message}" ); }
		}
		var expand = ScreenExpandTime > 0.001f ? ScreenExpandTime : 0.001f;
		var t = MathX.Clamp( (elapsed - ScreenOnTime) / expand, 0f, 1f );
		// WorldPanel uses its local Z axis as vertical; preserve its authored scale.
		_boundDisplay.LocalScale = new Vector3( _displayScale.x, _displayScale.y, _displayScale.z * (0.02f + 0.98f * t) );
		var panel = _display.GetPanel();
		if ( panel is not null ) panel.Style.Opacity = elapsed < ScreenOnTime ? 0f : (ScreenFlash ? 0.9f + 0.1f * (1f - t) : 1f);
	}
}
