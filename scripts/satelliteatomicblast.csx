using Sandbox;
using Sandbox.Rendering;
using Sandbox.Npcs;

// Entity-only effect. The regular presentation replicates the impact clock,
// handles spatial audio and retires the whole object after the smoke clears.
public sealed class SatelliteAtomicBlast : Component
{
	private const float Lifetime = 64f;
	private SatelliteStrikePresentation _impact;
	private ParticleEffect _cloud;
	private Particle[] _puffs;
	private float _nextFrame;
	private float _nextDamage;
	private SoundHandle _meter;
	private float _nextClick;
	private const float ReachScale = 1.4f;
	private const float BlastRadius = 4200f * ReachScale;
	private const float FalloutRadius = 6300f * ReachScale;
	private const float PeakDamage = 20f;
	private CameraComponent _camera;
	private CommandList _commands;
	private Material _radiation;

	internal static bool Detonate( GameObject source, Vector3 point )
	{
		if ( !Networking.IsHost || !source.IsValid() ) return false;
		using ( source.Scene.Push() )
		{
			var burst = Sandbox.GameObject.Clone( "effects/satellite_strike_presentation.prefab", new Transform( point ), null, false, "Atomic cloud" );
			if ( !burst.IsValid() ) return false;
			burst.Flags |= GameObjectFlags.NotSaved;
			var fx = burst.GetComponent<SatelliteStrikePresentation>( true );
			if ( !fx.IsValid() ) { burst.Destroy(); return false; }
			fx.Effect = (int)SatelliteFx.BombImpact;
			fx.Size = 820f * ReachScale;
			fx.Duration = Lifetime;
			fx.StartedAt = Time.Now;
			fx.SurfaceNormal = Vector3.Up;
			fx.FullVolume = true;
			var fallout = burst.Components.Create<SatelliteAtomicBlast>();
			burst.Enabled = true;
			burst.NetworkSpawn( true, null );
			fallout._nextDamage = 1f;
			fallout.TickFallout( 0f );
		}
		var damage = new DamageInfo( 950f, source, source ) { Position = point, Origin = point };
		damage.Tags.Add( "explosion" );
		damage.Tags.Add( "st_air_splash" );
		RadiusDamage.ApplyDamage( new Sphere( point, BlastRadius ), damage, 3f, source, true );
		source.Destroy();
		return true;
	}

	protected override void OnStart()
	{
		_impact = GetComponent<SatelliteStrikePresentation>();
		if ( !_impact.IsValid() ) return;
		var texture = Texture.Load( "textures/satellite_support/pyro/impact_sequences.vtex" );
		if ( !texture.IsValid() ) return;
		var node = new GameObject( GameObject, true, "Rising canopy" );
		node.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		node.Tags.Add( "satellite_fx" );
		_puffs = new Particle[(int)(32 + 16 * MathX.Clamp( SatelliteVfxSettings.GetQuality(), 0, 3 ))];
		_cloud = node.Components.Create<ParticleEffect>();
		_cloud.Lifetime = new ParticleFloat( Lifetime + 2f, Lifetime + 2f );
		_cloud.MaxParticles = _puffs.Length;
		_cloud.ApplyShape = false;
		_cloud.ApplyRotation = false;
		_cloud.ApplyAlpha = false;
		_cloud.ApplyColor = false;
		var sprites = node.Components.Create<ParticleSpriteRenderer>();
		sprites.ParticleEffect = _cloud;
		sprites.Sprite = Sprite.FromTexture( texture );
		sprites.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		sprites.DepthFeather = 180f;
		sprites.CameraFadeNear = 30f;
		sprites.CameraFadeFar = 470f;
		sprites.Lighting = false;
	}

	protected override void OnUpdate()
	{
		if ( !_impact.IsValid() ) return;
		var age = MathX.Clamp( Time.Now - _impact.StartedAt, 0f, Lifetime );
		if ( Networking.IsHost && age >= _nextDamage && age < Lifetime )
		{
			// Stay on the impact clock. Skip missed ticks instead of stacking damage.
			_nextDamage = (int)age + 1f;
			TickFallout( age );
		}
		
		UpdateScreen( age );
		if ( !_cloud.IsValid() || age < _nextFrame || age >= Lifetime ) return;
		_nextFrame = age + (age < 12f ? .033f : .07f);
		var rise = age / (age + 6f);
		var height = rise * 6150f;
		var spread = age / (age + 3f);
		var heat = MathX.Clamp( 1f - age / 10f, 0f, 1f );
		var fade = MathX.Clamp( (Lifetime - age) / 22f, 0f, 1f ) * MathX.Clamp( age / 1.4f, 0f, 1f );
		for ( var i = 0; i < _puffs.Length; i++ )
		{
			var stem = i % 3 == 0;
			var a = (i * 47 % 83) / 83f;
			var b = (i * 31 % 79) / 79f;
			var roll = Rotation.FromYaw( b * 360f + age * 9f ).Forward;
			var radial = Rotation.FromYaw( i * 137.5f + age * 1.2f ).Forward;
			var level = stem ? .06f + .87f * a : .99f - .11f * a;
			var radius = (stem ? 120f + b * 210f : 260f + 1500f * a + roll.x * 240f) * ReachScale;
			var width = ((stem ? 950f + 590f * b : 1460f + 780f * b) * spread + age * 10f) * ReachScale;
			var position = WorldPosition + Vector3.Up * (height * level + roll.y * spread * 210f)
				+ radial * radius * spread + Vector3.Forward * (level * age * 13f);
			var puff = _puffs[i];
			// Every particle lives longer than the effect. Each slot emits only once.
			if ( puff is null )
			{
				puff = _cloud.Emit( position, 0f );
				if ( puff is null ) continue;
				_puffs[i] = puff;
			}
			puff.Position = position;
			puff.Size = new Vector3( width, width * (stem ? 1.45f : .88f), width );
			puff.Angles = new Angles( 0f, 0f, b * 135f + age * (a - .5f) * 5f );
			puff.Sequence = stem ? 3 : 4;
			puff.SequenceTime = new Vector3( 0f, .18f + b * .1f + age * .009f, 0f );
			var grey = .23f + .13f * b + .14f * level;
			puff.Color = new Color( grey + heat * 2.8f, grey * .89f + heat * .94f, grey * .76f + heat * .18f );
			puff.Alpha = fade * .58f;
		}
	}

	private void TickFallout( float age )
	{
		foreach ( var player in Scene.GetAllComponents<Player>() )
			if ( player.IsValid() && player.Enabled && player.Health > 0f )
				Irradiate( player, player.WorldPosition, age );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc.IsValid() && npc.Enabled && npc.Health > 0f && npc is Component.IDamageable target )
				Irradiate( target, npc.WorldPosition, age );
	}

	public static float Exposure( Vector3 offset, float age )
	{
		if ( age < 0f || age >= Lifetime ) return 0f;
		// Follow the ground footprint on slopes without irradiating high flyovers.
		var horizontal = offset.WithZ( 0f ).LengthSquared / (FalloutRadius * FalloutRadius);
		if ( horizontal >= 1f ) return 0f;
		var height = MathX.Clamp( ((offset.z < 0f ? -offset.z : offset.z) - 800f) / 1600f, 0f, 1f );
		var elapsed = age / Lifetime;
		return (1f - horizontal) * (1f - height * height) * (1f - elapsed * elapsed);
	}

	private void Irradiate( Component.IDamageable target, Vector3 point, float age )
	{
		var exposure = Exposure( point - WorldPosition, age );
		if ( exposure <= 0f ) return;
		var damage = new DamageInfo( PeakDamage * exposure, GameObject, GameObject )
			{ Position = point, Origin = WorldPosition };
		damage.Tags.Add( "radiation" );
		target.OnDamage( damage );
	}

	private void UpdateScreen( float age )
	{
		var camera = Scene.Camera;
		if ( _camera != camera ) Detach();
		if ( !camera.IsValid() || age >= Lifetime ) { Detach(); return; }
		var distance = (camera.WorldPosition - WorldPosition).Length;
		var strength = MathX.Clamp( 1f - distance / 10500f, 0f, 1f );
		var afterglow = strength * MathX.Clamp( 1f - age / 19f, 0f, 1f );
		var player = Player.FindLocalPlayer();
		var fallout = player.IsValid() && player.Enabled && player.Health > 0f
			? Exposure( player.WorldPosition - WorldPosition, age ) : 0f;
		if ( fallout > 0f && Time.Now >= _nextClick && (_meter is null || !_meter.IsPlaying) )
		{
			_nextClick = Time.Now + .35f;
			_meter = SatelliteSpatialAudio.PlayLocal( "fallout_meter", .18f + fallout * .62f, .72f + fallout * .61f );
		}
		if ( fallout <= 0f && _meter is not null ) { _meter.Stop( .06f ); _meter = null; }
		if ( fallout > afterglow ) afterglow = fallout;
		if ( afterglow <= 0f ) { Detach(); return; }
		if ( _commands is null )
		{
			_radiation = Material.FromShader( "shaders/satellite_radiation.shader" );
			_commands = new CommandList( "Atomic afterimage" );
		}
		if ( !_radiation.IsValid() ) return;
		_commands.Reset();
		_commands.Attributes.GrabFrameTexture( "ColorBuffer" );
		_commands.Attributes.Set( "ExposureAmount", afterglow );
		_commands.Attributes.Set( "FlashAmount", strength * MathX.Clamp( 1f - age / 2.3f, 0f, 1f ) );
		_commands.Blit( _radiation );
		if ( _camera == camera ) return;
		_camera = camera;
		_camera.AddCommandList( _commands, Sandbox.Rendering.Stage.AfterPostProcess );
	}

	private void Detach()
	{
		_meter?.Stop( .05f );
		_meter = null;
		if ( _camera.IsValid() && _commands is not null )
			_camera.RemoveCommandList( _commands, Sandbox.Rendering.Stage.AfterPostProcess );
		_camera = null;
	}

	protected override void OnDisabled() => Detach();
	protected override void OnDestroy() => Detach();
}


