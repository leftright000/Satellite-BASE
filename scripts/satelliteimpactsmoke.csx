using Sandbox;

public sealed class SatelliteImpactSmoke : Component
{
	private const int GroundCount = 30;
	private const int StemCount = 22;
	private const int CapCount = 26;
	private readonly Particle[] _groundPuffs = new Particle[GroundCount];
	private readonly Particle[] _stemPuffs = new Particle[StemCount];
	private readonly Particle[] _capPuffs = new Particle[CapCount];
	private ParticleEffect _ground;
	private ParticleEffect _stem;
	private ParticleEffect _cap;
	private Vector3 _normal;
	private Vector3 _tangent;
	private Vector3 _across;
	private float _scale;
	private float _duration;
	private float _bearing;
	private TimeSince _age;

	internal void Configure( Vector3 normal, float size, float duration, float age )
	{
		_age = age;
		_duration = duration;
		_scale = size / 205f;
		_normal = normal.LengthSquared > 0.5f ? normal.Normal : Vector3.Up;
		var reference = _normal.z * _normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
		_tangent = Vector3.Cross( _normal, reference ).Normal;
		_across = Vector3.Cross( _normal, _tangent );
		_bearing = WorldPosition.x * 0.19f + WorldPosition.y * 0.31f;
		var texture = Texture.Load( "textures/satellite_support/impact_smoke.png" );
		if ( texture is null || !texture.IsValid )
		{
			Log.Warning( "Satellite impact smoke: impact_smoke texture unavailable" );
			return;
		}
		_ground = CreateEmitter( GameObject, "GroundRoll", texture, GroundCount, duration );
		_stem = CreateEmitter( GameObject, "MushroomStem", texture, StemCount, duration );
		_cap = CreateEmitter( GameObject, "MushroomCap", texture, CapCount, duration );
		UpdateCloud( age );
	}

	internal static ParticleEffect CreateEmitter( GameObject parent, string name, Texture texture, int capacity, float duration )
	{
		var node = new GameObject( parent, true, name );
		node.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		node.Tags.Add( "satellite_fx" );
		var emitter = node.Components.Create<ParticleEffect>( true );
		ConfigureEmitter( emitter, capacity, duration );
		var renderer = node.Components.Create<ParticleSpriteRenderer>( true );
		renderer.ParticleEffect = emitter;
		renderer.Sprite = Sprite.FromTexture( texture );
		ConfigureRenderer( renderer );
		return emitter;
	}

	internal static void ConfigureEmitter( ParticleEffect emitter, int capacity, float duration )
	{
		emitter.MaxParticles = capacity;
		var lifetime = duration + 1f;
		emitter.Lifetime = new ParticleFloat( lifetime, lifetime );
		emitter.ApplyShape = false;
		emitter.ApplyRotation = false;
		emitter.ApplyAlpha = false;
		emitter.ApplyColor = false;
	}

	internal static void ConfigureRenderer( ParticleSpriteRenderer renderer )
	{
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.DepthFeather = 52f;
		renderer.CameraFadeNear = 20f;
		renderer.CameraFadeFar = 130f;
		renderer.Lighting = true;
	}

	protected override void OnUpdate()
	{
		if ( _cap is not null ) UpdateCloud( (float)_age );
	}

	private void UpdateCloud( float age )
	{
		if ( age >= _duration )
		{
			GameObject.Destroy();
			return;
		}
		if ( age < 7f ) UpdateGround( age );
		else if ( _ground.Enabled )
		{
			_ground.Clear();
			_ground.Enabled = false;
		}
		UpdateStem( age );
		UpdateCap( age );
	}

	private void UpdateGround( float age )
	{
		var center = WorldPosition;
		for ( var i = 0; i < GroundCount; i++ )
		{
			var variation = Variation( i );
			var time = age - (i % 5) * 0.014f;
			var opacity = Fade( time, 4.5f + variation * 2.2f, 0.17f, 0.25f ) * 0.34f;
			if ( !ShouldDraw( _groundPuffs[i], opacity ) ) continue;
			var direction = Around( _bearing + i * (360f / GroundCount) + variation * 8f );
			var travel = GroundRadius( time, variation );
			var position = center + _scale * (direction * travel + _normal * (13f + 84f * DragTravel( time, 1.8f )));
			var size = _scale * (94f + 38f * variation + 86f * DragTravel( time, 0.8f ));
			_groundPuffs[i] = Place( _ground, _groundPuffs[i], position, size, size * 0.68f,
				new Color( 0.48f, 0.43f, 0.36f ), opacity, i * 19f + time * 10f );
		}
	}

	private void UpdateStem( float age )
	{
		var center = WorldPosition;
		for ( var i = 0; i < StemCount; i++ )
		{
			var variation = Variation( i + 13 );
			var time = age - StemBirth( i, StemCount );
			var opacity = Fade( time, _duration * (0.50f + 0.25f * variation), 0.25f, 0.48f ) * (0.33f + variation * 0.13f);
			if ( !ShouldDraw( _stemPuffs[i], opacity ) ) continue;
			var direction = Around( _bearing + i * 137.50776f );
			var rise = 29f + StemSpeed( variation ) * DragTravel( time, 0.95f + variation * 0.28f );
			var position = center + _scale * (_normal * rise + direction * (14f + 39f * variation) + Curl( time, i ));
			var size = _scale * (180f + 140f * variation) * (1f + 0.12f * DragTravel( time, 1f ));
			_stemPuffs[i] = Place( _stem, _stemPuffs[i], position, size, size * 1.16f,
				SmokeColor( time, 0.70f ), opacity, _bearing + i * 42f - time * 7f );
		}
	}

	private void UpdateCap( float age )
	{
		var center = WorldPosition;
		for ( var i = 0; i < CapCount; i++ )
		{
			var variation = Variation( i + 29 );
			var time = age - CapBirth( i );
			var lifetime = CapLifetime( _duration, variation );
			var opacity = Fade( time, lifetime, 0.50f, 0.50f ) * (0.25f + variation * 0.10f);
			if ( !ShouldDraw( _capPuffs[i], opacity ) ) continue;
			var direction = Around( _bearing + i * 137.50776f );
			var latitude = Rotation.FromPitch( -80f + 160f * (i + 0.5f) / CapCount ).Forward;
			var spherical = direction * latitude.x + _normal * latitude.z;
			var drift = DragTravel( time, 1.18f + variation * 0.42f );
			var position = center + _scale * (_normal * (350f + 224f * drift) +
				spherical * (48f + 65f * variation + (140f + 112f * variation) * drift) + Curl( time, i + 53 ));
			var size = _scale * (300f + 250f * variation) * (1f + 0.08f * drift);
			_capPuffs[i] = Place( _cap, _capPuffs[i], position, size, size * 0.87f,
				SmokeColor( time, 0.75f + variation * 0.47f ), opacity, _bearing + i * 64f + time * 4f );
		}
	}

	internal static bool ShouldDraw( Particle puff, float opacity )
	{
		if ( opacity > 0f ) return true;
		if ( puff is not null ) puff.Alpha = 0f;
		return false;
	}

	internal static Particle Place( ParticleEffect effect, Particle puff, Vector3 position, float width, float height, Color color, float opacity, float roll )
	{
		if ( puff is null ) puff = effect.Emit( position, 0f );
		puff.Position = position;
		puff.Size = new Vector3( width, height, width );
		puff.Angles = new Angles( 0f, 0f, roll );
		puff.Color = color;
		puff.Alpha = opacity;
		return puff;
	}

	private Vector3 Around( float angle )
	{
		var direction = Rotation.FromYaw( angle ).Forward;
		return _tangent * direction.x + _across * direction.y;
	}

	private Vector3 Curl( float time, int seed )
	{
		var curl = Around( _bearing + seed * 31.7f + time * 84f );
		var detail = Around( _bearing + seed * 17.1f - time * 167f );
		return (curl * 30f + detail * 9f) * DragTravel( time, 0.70f );
	}

	private static float Variation( int index ) => (index * 37 % 97) / 96f;
	internal static float DragTravel( float time, float drag ) => time / (1f + time * drag);
	internal static float GroundRadius( float time, float variation ) => 42f + (1050f + 415f * variation) * DragTravel( time, 4.15f );
	internal static float StemBirth( int index, int count ) => index * 0.80f / (count - 1f);
	internal static float StemSpeed( float variation ) => 450f + 300f * variation;
	internal static float CapBirth( int index ) => 0.30f + (index % 7) * 0.018f;
	internal static float CapLifetime( float duration, float variation ) => (duration - 0.42f) * (0.77f + 0.23f * variation);

	internal static float Fade( float time, float duration, float rise, float hold )
	{
		if ( time <= 0f || time >= duration ) return 0f;
		var appear = MathX.Clamp( time / rise, 0f, 1f );
		var left = MathX.Clamp( (duration - time) / (duration * (1f - hold)), 0f, 1f );
		return appear * left * left * (3f - 2f * left);
	}

	private static Color SmokeColor( float time, float hotLife )
	{
		var hot = 1f - MathX.Clamp( time / hotLife, 0f, 1f );
		var ash = MathX.Clamp( (time - 5f) / 20f, 0f, 1f );
		hot *= hot;
		return new Color( 0.39f + hot * 1.87f + ash * 0.15f,
			0.40f + hot * 0.63f + ash * 0.16f, 0.42f - hot * 0.20f + ash * 0.17f );
	}
}
