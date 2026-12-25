using Sandbox;

// A local, age-sampled vent. Particle slots are a ring of emission TIMES, not
// cloud lobes: reconstructing a late event never needs emitter history.
public sealed class SatelliteGasVent : Component
{
	private const int BodyCount = 32;
	private const int FringeCount = 16;
	private const int SourceCount = 6;
	private const int Capacity = BodyCount + FringeCount + SourceCount;
	private ParticleEffect _effect;
	private Particle[] _puffs = new Particle[Capacity];
	private int[] _identities = new int[Capacity];
	private Vector3 _source, _normal;
	private float _size, _duration, _stop, _next;
	private int _seed, _variant, _layers, _requested, _allowed;
	private bool _embedded, _whiteSmoke, _gasSheet;
	private TimeSince _age;
	private int _quality = -1;
	private ParticleSpriteRenderer _renderer;
	private readonly SatelliteEffectFit _fit = new();

	// Layers are INTERNAL: body=1, fringe=2, visible vent/source=4. The parent
	// presentation already translates the studio's external layer selection.
	public void Configure( int seed, Vector3 source, Vector3 normal, float size, float duration, float age, bool embedded, int variant = -1, int layers = 7, bool whiteSmoke = false )
	{
		Clear();
		_seed = seed;
		_variant = variant < 0 ? (seed & 0x7fffffff) % 3 : (int)MathX.Clamp( variant, 0, 2 );
		_layers = layers & 7;
		_normal = normal.LengthSquared > .5f ? normal.Normal : Vector3.Up;
		// The caller supplies the actual vent opening in world space. Do not
		// add a second canister offset or move this anchor with cloud growth.
		_source = source;
		_size = size;
		_duration = duration;
		_stop = duration * .82f;
		_embedded = embedded;
		_whiteSmoke = whiteSmoke;
		_age = age;
		_next = age;
		if ( size <= 0f || duration <= 0f || age >= duration || _layers == 0 ) return;
		var texture = Texture.Load( "textures/satellite_support/gas/gas_sequences.vtex" );
		_gasSheet = texture is not null && texture.IsValid && texture.SequenceCount == 2;
		if ( !_gasSheet ) texture = Texture.Load( "textures/satellite_support/pyro/impact_sequences.vtex" );
		if ( texture is null || !texture.IsValid || (!_gasSheet && texture.SequenceCount != 9) )
		{
			Log.Warning( "Satellite gas vent: smoke textures unavailable" );
			return;
		}
		var node = new GameObject( GameObject, true, "Gas parcels from one vent" );
		node.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		node.Tags.Add( "satellite_fx" );
		_effect = node.Components.Create<ParticleEffect>( true );
		_effect.MaxParticles = Capacity;
		_effect.Lifetime = new ParticleFloat( duration + 2f, duration + 2f );
		_effect.ApplyShape = false;
		_effect.ApplyRotation = false;
		_effect.ApplyAlpha = false;
		_effect.ApplyColor = false;
		var renderer = node.Components.Create<ParticleSpriteRenderer>( true );
		_renderer = renderer;
		renderer.ParticleEffect = _effect;
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.DepthFeather = MathX.Clamp( size * .028f, 2f, 16f );
		renderer.CameraFadeNear = 1f;
		renderer.CameraFadeFar = MathX.Clamp( size * .07f, 6f, 36f );
		// White smoke retains baked scattering; native lighting clips its core
		// in sunlight. The darker chemical tint keeps scene lighting enabled.
		renderer.Lighting = !whiteSmoke;
		_puffs = new Particle[Capacity];
		_identities = new int[Capacity];
		for ( var i = 0; i < Capacity; i++ ) _identities[i] = -1;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		Draw( age );
	}

	internal int Request()
	{
		_requested = 0;
		if ( !_effect.IsValid() || (float)_age >= _duration ) return 0;
		var quality = EffectiveQuality();
		for ( var slot = 0; slot < Capacity; slot++ )
			if ( Eligible( slot, quality ) ) _requested++;
		return _requested;
	}

	private int EffectiveQuality()
	{
		var quality = SatelliteVfxSettings.GetQuality();
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return quality;
		var distance = (camera.WorldPosition - _source).LengthSquared;
		return distance > 6500f * 6500f ? 0 : distance > 3200f * 3200f && quality > 1 ? 1 : quality;
	}

	private bool Eligible( int slot, int quality )
	{
		var layer = slot < BodyCount ? 1 : slot < BodyCount + FringeCount ? 2 : 4;
		if ( (_layers & layer) == 0 ) return false;
		var local = layer == 1 ? slot : layer == 2 ? slot - BodyCount : slot - BodyCount - FringeCount;
		return quality == 0 ? layer == 1 ? local % 8 == 0 : layer == 4 && local == 0 :
			quality == 1 ? local % 4 == 0 : quality == 2 ? local % 4 != 3 : true;
	}

	internal void ApplyBudget( int total, int budget )
	{
		var allowed = total <= budget ? _requested : _requested * budget / total;
		if ( allowed == _allowed ) return;
		_allowed = allowed;
		_next = 0f;
	}

	protected override void OnUpdate()
	{
		if ( !_effect.IsValid() ) return;
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		var age = (float)_age;
		if ( _quality != EffectiveQuality() )
		{
			_next = 0f;
			Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
			Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		}
		if ( age < _next ) return;
		var quality = EffectiveQuality();
		_next = age + (quality == 0 ? .20f : quality == 1 ? .10f : .05f);
		Draw( age );
	}

	private void Draw( float age )
	{
		if ( age >= _duration ) { Clear(); return; }
		var quality = EffectiveQuality();
		_quality = quality;
		_renderer.Lighting = !_whiteSmoke && quality >= 2;
		var rank = 0;
		var anchor = BudgetAnchor( age, quality );
		for ( var slot = 0; slot < Capacity; slot++ )
		{
			// Rank only eligible slots: the quality reduction must not also
			// count as pressure from other emitters in the shared allocation.
			if ( !Eligible( slot, quality ) ) { Retire( slot ); continue; }
			var divisor = _requested > 0 ? _requested : 1;
			var offset = (rank - anchor + divisor) % divisor;
			var selected = offset * _allowed % divisor < _allowed;
			rank++;
			if ( !selected ) { Retire( slot ); continue; }
			var layer = slot < BodyCount ? 1 : slot < BodyCount + FringeCount ? 2 : 4;
			var local = layer == 1 ? slot : layer == 2 ? slot - BodyCount : slot - BodyCount - FringeCount;
			var count = layer == 1 ? BodyCount : layer == 2 ? FringeCount : SourceCount;
			var interval = layer == 1 ? .23f : layer == 2 ? .36f : .14f;
			var birth = BirthAt( local, count, interval, age, _stop );
			if ( birth > _stop ) { Retire( slot ); continue; }
			var time = age - birth;
			var serial = MathX.FloorToInt( birth / interval + .5f ) + layer * 1009;
			var variation = Sample( _seed, serial, 0 );
			// Every life is shorter than this layer's ring period: a slot cannot
			// overwrite a visible puff. The source continues emitting new wisps.
			var life = layer == 1 ? 5f + 2.2f * variation : layer == 2 ? 4.2f + 1.4f * variation : .58f + .22f * variation;
			if ( life > _duration - birth ) life = _duration - birth;
			var fade = OpacityAt( time, life, layer == 4 ? .12f : .42f, layer == 4 ? .30f : life * .48f );
			if ( fade <= 0f ) { Retire( slot ); continue; }
			var aspect = layer == 4 ? 1.24f : .84f + .24f * Sample( _seed, serial, 1 );
			var width = ParcelWidth( _seed, serial, _size, time, layer, _whiteSmoke );
			var fit = FitParcel( serial, time, layer, aspect );
			if ( fit is null ) { Retire( slot ); continue; }
			var radius = ContainmentRadius( width, aspect );
			var compression = MathX.Clamp( fit.Radius.x / radius, 0f, 1f );
			if ( compression < .08f ) { Retire( slot ); continue; }
			width *= compression;
			var puff = _puffs[slot];
			// A child emitter may have cleared independently of our callback.
			if ( puff is not null && !Owns( puff ) )
			{
				_puffs[slot] = null;
				_identities[slot] = -1;
				puff = null;
			}
			if ( _identities[slot] != serial ) { Retire( slot ); puff = null; }
			if ( puff is null )
			{
				puff = _effect.Emit( fit.Center, 0f );
				if ( puff is null ) continue;
				_puffs[slot] = puff;
				_identities[slot] = serial;
			}
			puff.Position = fit.Center;
			puff.Size = new Vector3( width, width * aspect, width );
			puff.Angles = new Angles( 0f, 0f, variation * 360f + time * (Sample( _seed, serial, 2 ) - .5f) * 19f );
			// Column at the opening, dispersed haze in the body. The earlier
			// billow/haze phases contain closed caps that read as giant discs
			// when overlapped; the broken haze silhouette blends without rims.
			puff.Sequence = _gasSheet ? (layer == 4 ? 0 : 1) : (layer == 4 ? 3 : 8);
			var phase = layer == 4 ? .10f + .10f * MathX.Clamp( time / life, 0f, 1f ) :
				(layer == 2 ? .60f : .56f) + .10f * MathX.Clamp( time / life, 0f, 1f );
			puff.SequenceTime = new Vector3( 0f, phase, 0f );
			var shade = .86f + .20f * variation;
			puff.Color = _whiteSmoke ? new Color( .85f * shade, .87f * shade, .89f * shade ) : new Color( .35f * shade, .39f * shade, .28f * shade );
			var opacity = layer == 4 ? .42f : layer == 2 ? .28f : _whiteSmoke ? .85f : .78f;
			var qualityGain = quality == 0 ? 1.65f : quality == 1 ? 1.35f : quality == 2 ? 1.12f : 1f;
			puff.Alpha = MathX.Clamp( fade * opacity * qualityGain * compression, 0f, 1f );
		}
	}

	private int BudgetAnchor( float age, int quality )
	{
		if ( _allowed <= 0 || _allowed >= _requested ) return 0;
		// Keep a mature body parcel when pressure leaves only one slot. The
		// short source wisps have gaps, so selecting only the last slot can
		// erase an active hazard's cue. No collision work in this small scan.
		var rank = 0;
		for ( var slot = 0; slot < Capacity; slot++ )
		{
			if ( !Eligible( slot, quality ) ) continue;
			if ( slot < BodyCount )
			{
				var birth = BirthAt( slot, BodyCount, .23f, age, _stop );
				var serial = MathX.FloorToInt( birth / .23f + .5f ) + 1009;
				var life = 5f + 2.2f * Sample( _seed, serial, 0 );
				if ( life > _duration - birth ) life = _duration - birth;
				if ( birth <= _stop && OpacityAt( age - birth, life, .42f, life * .48f ) > .05f ) return rank;
			}
			rank++;
		}
		return 0;
	}

	// Reconstruct the SAME source-connected path on each sample against CURRENT
	// obstacles. Small parcels can rise/slide and then expand; there is no one
	// room-sized thin box and no shared straight clipping plane in the outline.
	private SatelliteEffectFit FitParcel( int serial, float time, int layer, float aspect )
	{
		var center = _source;
		var radius = ContainmentRadius( ParcelWidth( _seed, serial, _size, 0f, layer, _whiteSmoke ), aspect );
		if ( !Empty( center, radius ) ) return null;
		var steps = MathX.Clamp( MathX.CeilToInt( time / .65f ), 2, 6 );
		for ( var step = 1; step <= steps; step++ )
		{
			var at = time * step / steps;
			var wanted = _source + ParcelOffset( _seed, serial, _variant, _size, at, _embedded, layer, _whiteSmoke );
			wanted += _normal * (_size * (_embedded ? .026f : .008f) * at / (at + .20f));
			var half = Vector3.One * (radius + .35f);
			var trace = Scene.Trace.Box( new BBox( -half, half ), center, wanted )
				.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
			if ( trace.StartedSolid ) return null;
			center = trace.Hit ? trace.EndPosition + trace.Normal * .40f : wanted;
			if ( trace.Hit )
			{
				var remaining = wanted - center;
				var slide = remaining - trace.Normal * Vector3.Dot( remaining, trace.Normal );
				var wall = Scene.Trace.Box( new BBox( -half, half ), center, center + slide )
					.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
				if ( wall.StartedSolid ) return null;
				center = wall.Hit ? wall.EndPosition + wall.Normal * .40f : center + slide;
			}
			var grow = ContainmentRadius( ParcelWidth( _seed, serial, _size, at, layer, _whiteSmoke ), aspect );
			if ( Empty( center, grow ) ) radius = grow;
			else
			{
				// Uniformly compress a rounded parcel rather than cropping a row
				// of sprites into the same rectangular room silhouette.
				var low = radius;
				var high = grow;
				for ( var search = 0; search < 4; search++ )
				{
					var middle = (low + high) * .5f;
					if ( Empty( center, middle ) ) low = middle;
					else high = middle;
				}
				radius = low;
			}
		}
		// This final full-extent overlap also catches geometry moved into a
		// parcel; it is never allowed to retain a stale fit from an earlier age.
		if ( !Empty( center, radius ) ) return null;
		_fit.Center = center;
		_fit.Radius = Vector3.One * radius;
		return _fit;
	}

	private bool Empty( Vector3 center, float radius )
	{
		var half = Vector3.One * (radius + .35f);
		var trace = Scene.Trace.Box( new BBox( -half, half ), center, center + Vector3.Up * .001f )
			.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
		return !trace.StartedSolid && !trace.Hit;
	}

	internal static float BirthAt( int slot, int count, float interval, float age, float stop )
	{
		var first = slot * interval;
		var sampleAge = age < stop ? age : stop;
		var cycle = MathX.FloorToInt( (sampleAge - first) / (count * interval) );
		if ( cycle < 0 ) cycle = 0;
		return first + cycle * count * interval;
	}

	internal static float OpacityAt( float time, float life, float rise, float fall )
	{
		if ( time <= 0f || time >= life || life <= 0f ) return 0f;
		var appear = MathX.Clamp( time / rise, 0f, 1f );
		var disappear = MathX.Clamp( (life - time) / fall, 0f, 1f );
		return appear * appear * (3f - 2f * appear) * disappear * disappear * (3f - 2f * disappear);
	}

	// A camera-facing, rolled quad fits in its half-diagonal sphere. Sweeping
	// that sphere's AABB covers visible corners at EVERY camera angle, unlike
	// treating Particle.Size's second component as a fixed world-space axis.
	internal static float ContainmentRadius( float width, float aspect ) => new Vector3( width, width * aspect, 0f ).Length * .5f;

	internal static Vector3 ParcelOffset( int seed, int serial, int variant, float size, float time, bool embedded, int layer, bool whiteSmoke = false )
	{
		var a = Sample( seed, serial, 0 );
		var b = Sample( seed, serial, 1 );
		var bearing = Sample( seed, 0, 5 ) * 360f;
		var along = Rotation.FromYaw( bearing ).Forward;
		var across = Vector3.Cross( Vector3.Up, along );
		var radial = Rotation.FromYaw( bearing + serial * 137.50776f + a * 35f ).Forward;
		var travel = time / (time + (whiteSmoke ? .35f : layer == 4 ? .40f : 2.6f));
		var spread = layer == 4 ? .012f : layer == 2 ? (whiteSmoke ? .48f : .32f) : (whiteSmoke ? .30f : .18f);
		var outward = radial * (spread * (.35f + .65f * a) * travel);
		var roll = Rotation.FromYaw( a * 360f + time * (22f + b * 17f) ).Forward;
		var curl = across * ((roll.y - Rotation.FromYaw( a * 360f ).Forward.y) * .055f * travel);
		var drift = along * ((variant == 1 ? .22f : .09f) * travel + .010f * time);
		if ( !whiteSmoke && layer != 4 ) { drift *= .65f; curl *= .65f; }
		if ( layer == 4 ) { drift *= .035f; curl *= .06f; }
		if ( variant == 0 ) outward *= .72f;
		if ( variant == 2 ) curl *= 1.8f;
		var lift = layer == 4 ? .11f * time / (time + .20f) + .045f * time :
			(whiteSmoke ? .25f + .10f * b : .12f + .04f * b) * time / (time + 2.5f) + (whiteSmoke ? .010f : .006f) * time;
		if ( layer != 4 )
		{
			// Rising column, low wind bank, or two spreading shoulders. All
			// three keep the same vent, emission cadence and event lifetime.
			outward *= variant == 0 ? .65f : 1f;
			lift *= variant == 0 ? (whiteSmoke ? 1.5f : 1.2f) : variant == 1 ? .9f : 1f;
			if ( variant == 1 ) outward += along * ((whiteSmoke ? .30f : .16f) * travel);
			if ( variant == 2 ) outward += across * ((serial % 2 == 0 ? 1f : -1f) * (whiteSmoke ? .12f : .07f) * travel);
		}
		if ( whiteSmoke && layer != 4 )
		{
			outward *= 1.48f;
			lift *= .35f + .87f * time / (time + .65f);
		}
		if ( embedded ) lift *= 1.12f;
		return (outward + curl + drift + Vector3.Up * lift) * size;
	}

	internal static float ParcelWidth( int seed, int serial, float size, float time, int layer, bool whiteSmoke = false )
	{
		var variation = .85f + .30f * Sample( seed, serial, 2 );
		if ( whiteSmoke && layer != 4 ) time *= 2.6f;
		// Each emission is a local wisp, not half of the finished cloud. The
		// old body width magnified the atlas's closed silhouette into lobes.
		var width = layer == 4 ? .010f + .075f * time / (time + .24f) :
			layer == 2 ? .008f + (whiteSmoke ? .28f : .20f) * time / (time + 2.2f) : .010f + (whiteSmoke ? .52f : .24f) * time / (time + 1.4f);
		return width * size * variation;
	}

	private static float Sample( int seed, int serial, int channel )
	{
		var n = ((seed & 0x7fffffff) % 997 + (serial % 997) * 79 + channel * 167) % 997;
		return (n * n * 23 + n * 83 + 17) % 991 / 990f;
	}

	private bool Owns( Particle puff )
	{
		return _effect.IsValid() && _effect.Particles.Contains( puff );
	}

	private void Retire( int slot )
	{
		var puff = _puffs[slot];
		if ( puff is null ) return;
		// Native simulation recomputes DeathTime from Lifetime every step.
		// Retire through the owning emitter so hidden old parcels leave its pool.
		if ( Owns( puff ) ) _effect.Terminate( puff );
		_puffs[slot] = null;
		_identities[slot] = -1;
	}

	private void Clear()
	{
		for ( var slot = 0; slot < Capacity; slot++ ) Retire( slot );
		if ( _effect.IsValid() ) _effect.GameObject.Destroy();
		_effect = null;
		_allowed = 0;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	protected override void OnDisabled()
	{
		// Visibility/scene streaming may toggle a live parent. Preserve the
		// emitter so the same event can reconstruct its current age on resume.
		if ( _effect.IsValid() ) _effect.Clear();
		for ( var slot = 0; slot < Capacity; slot++ )
		{
			_puffs[slot] = null;
			_identities[slot] = -1;
		}
		_allowed = 0;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}
	protected override void OnEnabled()
	{
		_next = 0f;
		if ( _effect.IsValid() )
		{
			Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
			Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		}
	}
	protected override void OnDestroy() => Clear();
}
