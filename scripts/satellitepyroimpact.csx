using Sandbox;

// All positions and animation phases are sampled from impact age. No emitter
// history or per-particle network messages are required to reconstruct a hit.
public sealed class SatellitePyroImpact : Component
{
	private const int FullCount = 704;
	private const float BottomPadding = 0.48f;
	private const string Sheet = "textures/satellite_support/pyro/impact_sequences.vtex";
	private ParticleEffect _smoke;
	private ParticleEffect _fire;
	private ParticleSpriteRenderer _heat;
	private ModelRenderer _interior;
	private Particle[] _slots;
	private Vector3[] _variations;
	private Vector3[] _directions;
	private Vector3 _normal;
	private Vector3 _right;
	private Vector3 _forward;
	private Vector3 _wallNormal;
	private Vector3 _wallUp;
	private Vector3 _wallEdges;
	private float _scale;
	private float _duration;
	private float _bearing;
	private float _columnHeight;
	private float _dustReach;
	private float _riseTime = 1f;
	private float _ignitionTime = 0.62f;
	private Vector2 _ignitionShape;
	private float _fork;
	private float _skirt;
	private int _preferred;
	private int _qualityCount;
	private int _allowed;
	private int _requested;
	private float _plumeSteps;
	private float _nextSample;
	private TimeSince _age;
	private int _seed;
	private int _visualOffset;
	private int _layers;
	private int _renderQuality = -1;
	private ParticleSpriteRenderer _smokeRenderer;
	private int _variationCount;
	private bool _explicitVariant;
	private SatelliteEffectEnvelope _envelope;

	internal void Configure( Vector3 normal, float size, float duration, bool full, SatelliteFx effect, float age )
		=> Configure( normal, size, duration, full, effect, age, -1, 0, 7 );

	internal void Configure( Vector3 normal, float size, float duration, bool full, SatelliteFx effect, float age, int previewVariant, int visualSeed, int previewLayers )
	{
		_explicitVariant = previewVariant >= 0;
		// Networked visualSeed is authoritative when supplied. A deterministic
		// position-derived fallback keeps reconstructed impacts stable.
		_seed = visualSeed != 0 ? visualSeed : MathX.FloorToInt( WorldPosition.x * 13f + WorldPosition.y * 31f + WorldPosition.z * 7f );
		_visualOffset = (_seed & 0x7fffffff) % FullCount;
		var variantIndex = previewVariant < 0 ? (_seed & 0x7fffffff) % 3 : MathX.Clamp( previewVariant, 0, 2 );
		_layers = previewLayers & 7;
		_age = age;
		_duration = duration;
		_normal = normal.LengthSquared > 0.5f ? normal.Normal : Vector3.Up;
		if ( _normal.z * _normal.z < 0.58f * 0.58f )
		{
			_wallNormal = _normal;
			_normal = Vector3.Up;
			_right = _wallNormal.WithZ( 0f ).Normal;
		}
		else
		{
			var reference = _normal.z * _normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
			_right = Vector3.Cross( _normal, reference ).Normal;
		}
		_forward = Vector3.Cross( _normal, _right ).Normal;
		_scale = size / 205f * (effect == SatelliteFx.BombImpact ? full ? 1f : 0.72f : 0.67f);
		if ( _layers == 0 || age >= duration ) { _preferred = 0; return; }
		var fullCount = effect == SatelliteFx.BombImpact && full ? FullCount : full ? 236 : 168;
		// Reserve the family ceiling once; live quality changes select a prefix
		// through Request without replacing emitters or restarting the effect.
		_preferred = fullCount;
		_envelope = new SatelliteEffectEnvelope();
		var envelopeOrigin = WorldPosition + _normal * (20f * _scale);
		_envelope.Probe( Scene, envelopeOrigin, envelopeOrigin + _forward * (1700f * _scale) + _normal * (2050f * _scale), new Vector3( 1550f, 1550f, 2050f ) * _scale );
		if ( _wallNormal.LengthSquared > 0.5f )
		{
			_wallUp = Vector3.Cross( _wallNormal, _forward ).Normal;
			if ( HasWallAt( WorldPosition ) )
				_wallEdges = new Vector3( WallEdge( _wallUp ), WallEdge( -_forward ), WallEdge( _forward ) );
		}
		_columnHeight = effect == SatelliteFx.RocketImpact ? 1.16f : effect == SatelliteFx.ShellImpact ? 0.86f : 1f;
		_dustReach = effect == SatelliteFx.ShellImpact ? 1.12f : effect == SatelliteFx.RocketImpact ? 0.86f : 1f;
		// Shells spread across the surface; a rocket makes a narrower, taller burst.
		_ignitionTime = effect == SatelliteFx.ShellImpact ? 0.47f : effect == SatelliteFx.RocketImpact ? 0.54f : 0.68f;
		_ignitionShape = effect == SatelliteFx.ShellImpact ? new Vector2( 1.13f, 0.68f ) :
			effect == SatelliteFx.RocketImpact ? new Vector2( 0.74f, 1.17f ) : new Vector2( 1f, 0.90f );
		_bearing = WorldPosition.x * 0.19f + WorldPosition.y * 0.31f + WorldPosition.z * 0.07f;
		if ( effect == SatelliteFx.BombImpact )
		{
			var style = variantIndex;
			_fork = style == 2 ? 1f : 0f;
			_skirt = style == 1 ? 1f : 0f;
			_columnHeight = 1f - 0.48f * _skirt + 0.12f * _fork;
			_dustReach = 1f + 0.30f * _skirt - 0.07f * _fork;
			_riseTime = 1f + 0.62f * _skirt - 0.32f * _fork;
		}
		else if ( effect == SatelliteFx.ShellImpact )
		{
			// Artillery stays low and broad; the seeded profile changes bank and
			// plume silhouette while preserving impact scale and lifetime.
			_skirt = variantIndex == 0 ? 1f : 0f;
			_fork = variantIndex == 2 ? 0.55f : 0f;
			_dustReach *= variantIndex == 1 ? 0.88f : variantIndex == 2 ? 1.12f : 1.18f;
			_columnHeight *= variantIndex == 0 ? 0.76f : variantIndex == 2 ? 1.18f : 0.96f;
			_riseTime = variantIndex == 0 ? 1.22f : variantIndex == 1 ? 0.88f : 0.96f;
			_ignitionShape *= variantIndex == 0 ? new Vector2( 1.13f, 0.77f ) :
				variantIndex == 1 ? new Vector2( 0.86f, 0.90f ) : new Vector2( 0.92f, 1.12f );
		}
		else if ( effect == SatelliteFx.RocketImpact )
		{
			// Rocket variants emphasize a straight column, paired shoulders or a
			// splayed crown rather than scaling up the artillery composition.
			_fork = variantIndex == 2 ? 1f : variantIndex == 1 ? 0.28f : 0f;
			_skirt = variantIndex == 1 ? 0.52f : 0f;
			_columnHeight *= variantIndex == 0 ? 1.22f : variantIndex == 1 ? 0.86f : 1.08f;
			_dustReach *= variantIndex == 0 ? 0.74f : variantIndex == 1 ? 1.18f : 0.94f;
			_riseTime = variantIndex == 0 ? 0.78f : variantIndex == 1 ? 1.20f : 0.92f;
			_ignitionShape *= variantIndex == 0 ? new Vector2( 0.76f, 1.24f ) :
				variantIndex == 1 ? new Vector2( 1.05f, 0.86f ) : new Vector2( 0.87f, 1.08f );
		}
		// The prefab supplies the mount-specific silhouette before the first frame.
		if ( effect == SatelliteFx.ShellImpact && GameObject.Parent.IsValid() )
		{
			var parent = GameObject.Parent.GetComponent<SatelliteStrikePresentation>();
			if ( parent.IsValid() && (parent.MountFx == 3 || parent.MountFx == 5) )
			{
				var light = parent.MountFx == 5;
				_skirt = 0f;
				_fork = light ? 0f : .45f;
				_columnHeight = light ? 1.24f : 1.65f;
				_dustReach = light ? .61f : .78f;
				_riseTime = light ? .53f : .69f;
				_ignitionTime = light ? .15f : .23f;
				_ignitionShape = light ? new Vector2( .42f, .73f ) : new Vector2( .55f, .94f );
			}
		}
		var texture = Texture.Load( Sheet );
		if ( texture is null || texture.SequenceCount != 9 )
		{
			Log.Warning( "Satellite Pyro: missing nine-sequence impact texture" );
			_preferred = 0;
			return;
		}
		_smoke = Layer( "Pyro smoke and rolling dust", texture, true );
		_fire = Layer( "Pyro ignition and heat", texture, false );
		_smoke.Enabled = (_layers & 1) != 0 || (_layers & 4) != 0;
		_fire.Enabled = (_layers & 2) != 0;
		var slices = Texture.Load( "textures/satellite_support/pyro/crown_volume.vtex" );
		if ( (_layers & 1) != 0 && slices.IsValid() && slices.Width == 512 && slices.Height == 512 )
		{
			var volume = new GameObject( GameObject, true, "Mixed dust and smoke interior" );
			volume.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			volume.Tags.Add( "satellite_fx" );
			volume.WorldRotation = Rotation.LookAt( _right, _normal );
			_interior = SatelliteFxMesh.AddSmoke( volume );
		}
		else if ( (_layers & 1) != 0 )
		{
			Log.Warning( "Satellite Pyro: crown volume unavailable; using the impact sprite fallback" );
		}
		if ( _interior.IsValid() )
		{
			_interior.Enabled = false;
			_interior.Attributes.Set( "CrownVolume", slices );
			_interior.Attributes.Set( "PlumeMode", 1f );
			_interior.Attributes.Set( "PlumeBottomPadding", BottomPadding );
			_interior.Attributes.Set( "PlumeFork", _fork );
			_interior.Attributes.Set( "PlumeSkirt", _skirt );
			_interior.Attributes.Set( "PlumeUp", _normal );
			_interior.Attributes.Set( "PlumeAcross", _right );
			_interior.Attributes.Set( "PlumeSeed", WorldPosition );
			_interior.Attributes.Set( "IgnitionTime", _ignitionTime );
			_interior.Attributes.Set( "IgnitionShape", _ignitionShape );
			if ( _wallNormal.LengthSquared > 0.5f )
			{
				_interior.Attributes.Set( "PlumeWallNormal", _wallNormal );
				_interior.Attributes.Set( "PlumeWallPoint", WorldPosition );
				_interior.Attributes.Set( "PlumeWallUp", _wallUp );
				_interior.Attributes.Set( "PlumeWallEdges", _wallEdges );
				_interior.Attributes.Set( "PlumeWallFeather", 76f * _scale );
			}
		}
		_heat.Enabled = (_layers & 2) != 0 && age < ( _interior.IsValid() ? _ignitionTime : 1.42f );
		_slots = new Particle[_preferred];
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	// The replicated visual size and full-volume flag pick a family; impact
	// position breaks ties so hits in the same run do not all open alike.
	internal static int BombShape( float size, bool full, Vector3 position )
	{
		var width = size * (full ? 1f : 0.72f);
		var cell = MathX.FloorToInt( position.x / 96f ) * 17 + MathX.FloorToInt( position.y / 96f ) * 31;
		var alternate = (cell & 3) == 1;
		if ( width < 170f ) return alternate ? 2 : 1;
		return width > 235f || alternate ? 2 : 0;
	}

	private ParticleEffect Layer( string name, Texture texture, bool lit )
	{
		var node = new GameObject( GameObject, true, name );
		node.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		node.Tags.Add( "satellite_fx" );
		var effect = node.Components.Create<ParticleEffect>();
		effect.Lifetime = new ParticleFloat( _duration + 2f, _duration + 2f );
		effect.MaxParticles = _preferred;
		effect.ApplyShape = false;
		effect.ApplyRotation = false;
		effect.ApplyAlpha = false;
		effect.ApplyColor = false;
		var renderer = node.Components.Create<ParticleSpriteRenderer>();
		renderer.ParticleEffect = effect;
		renderer.Sprite = Sprite.FromTexture( texture );
		renderer.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.DepthFeather = 64f * _scale;
		renderer.CameraFadeNear = 12f;
		renderer.CameraFadeFar = 115f * _scale;
		renderer.Lighting = lit;
		if ( !lit )
		{
			_heat = renderer;
			renderer.NormalTexture = Texture.Load( "textures/satellite_support/pyro/heat_gradient.vtex" );
			renderer.Refraction = true;
			renderer.RefractionStrength = new ParticleFloat( 2.2f, 2.2f );
		}
		else _smokeRenderer = renderer;
		return effect;
	}

	internal int Request( bool hasCamera, Vector3 eye )
	{
		_requested = 0;
		if ( _slots is null || (float)_age >= _duration ) return 0;
		var quality = MathX.Clamp( SatelliteVfxSettings.GetQuality(), 0, 3 );
		// Sparse cards add detail; a low-sample plume keeps the smoke connected
		// on the lowest tiers without restoring the full volume cost.
		_qualityCount = quality == 0 ? (_preferred == FullCount ? 12 : 8) :
			quality == 1 ? (_preferred == FullCount ? 64 : 32) : quality == 2 ? _preferred / 2 : _preferred;
		var distance = hasCamera ? (eye - WorldPosition).LengthSquared : 0f;
		_requested = distance > 9500f * 9500f ? _qualityCount / 8 : distance > 4800f * 4800f ? _qualityCount / 3 : _qualityCount;
		return _requested;
	}

	internal void ApplyBudget( int total, int active, int budget )
	{
		var allowed = total <= budget ? _requested : _requested * budget / total;
		if ( allowed != _allowed )
		{
			for ( var slot = allowed; slot < _allowed; slot++ ) Retire( slot );
			_allowed = allowed;
			_nextSample = 0f;
		}
		var reduced = active > 2 || _requested < _qualityCount;
		var quality = SatelliteVfxSettings.GetQuality();
		var steps = quality == 0 ? (reduced ? 6f : 8f) : quality == 1 ? (reduced ? 8f : 12f) :
			quality == 2 ? (reduced ? 12f : 18f) : reduced ? 22f : 36f;
		if ( !_interior.IsValid() || steps == _plumeSteps ) return;
		_plumeSteps = steps;
		_interior.Attributes.Set( "PlumeSteps", steps );
	}

	private bool Owns( ParticleEffect owner, Particle particle )
	{
		return owner.IsValid() && owner.Particles.Contains( particle );
	}

	private void Retire( int slot )
	{
		var particle = _slots[slot];
		if ( particle is null ) return;
		var index = IndexAt( slot );
		var owner = index >= 680 ? _fire : _smoke;
		if ( Owns( owner, particle ) ) owner.Terminate( particle );
		_slots[slot] = null;
	}

	protected override void OnUpdate()
	{
		if ( _slots is null ) return;
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		var age = (float)_age;
		if ( _renderQuality != SatelliteVfxSettings.GetQuality() ) _nextSample = 0f;
		if ( age < _nextSample ) return;
		var quality = SatelliteVfxSettings.GetQuality();
		_nextSample = age + (quality == 0 ? 0.20f : quality == 1 ? 0.10f : age < 1.5f ? 0.016f : age < 6f ? 0.040f : 0.075f);
		Draw( age );
	}

	protected override void OnEnabled()
	{
		if ( _slots is not null ) Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	protected override void OnDisabled()
	{
		if ( _slots is null ) return;
		// Native emitters also clear on parent disable. Drop our references
		// regardless of callback order: released objects may already be reused.
		if ( _smoke.IsValid() ) _smoke.Clear();
		if ( _fire.IsValid() ) _fire.Clear();
		for ( var slot = 0; slot < _slots.Length; slot++ ) _slots[slot] = null;
		_allowed = 0;
		if ( _interior.IsValid() ) _interior.Enabled = false;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	private static float Sample( int index, int channel )
	{
		var n = (index * 67 + channel * 89 + 23) % 997;
		return ((n * n * 23 + n * 97) % 991) / 990f;
	}

	private Vector3 Around( float bearing )
	{
		var turn = Rotation.FromYaw( bearing ).Forward;
		return _right * turn.x + _forward * turn.y;
	}

	private int IndexAt( int slot )
	{
		if ( _renderQuality >= 2 || _renderQuality < 0 ) return (slot * 293 + _visualOffset) % FullCount;
		// Always retain one ignition card, then sparse ground and column cues.
		if ( slot == 0 ) return 680;
		return _renderQuality == 0 ? (slot % 3 == 0 ? slot * 27 % 360 : 360 + slot * 37 % 320) : (slot * 293 + _visualOffset) % 680;
	}

	private void Draw( float age )
	{
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality != _renderQuality )
		{
			// Slot ownership changes with the cheap composition: clear before
			// native particles can be reused by a different layer.
			_smoke.Clear();
			_fire.Clear();
			for ( var slot = 0; slot < _preferred; slot++ ) _slots[slot] = null;
			_renderQuality = quality;
			_variations = null;
			_variationCount = 0;
			_smokeRenderer.Lighting = quality >= 2;
			_heat.Refraction = quality >= 2;
		}
		var hasInterior = _interior.IsValid();
		if ( _interior.IsValid() && !hasInterior ) _interior.Enabled = false;
		_heat.Enabled = (_layers & 2) != 0 && age < (hasInterior ? _ignitionTime : 1.42f);
		// Drop every released reference before Emit can reuse a native Particle
		// still held by a later slot with a different birth or lifetime.
		for ( var slot = 0; slot < _allowed; slot++ )
		{
			var index = IndexAt( slot );
			var owner = index >= 680 ? _fire : _smoke;
			if ( _slots[slot] is not null && !Owns( owner, _slots[slot] ) ) _slots[slot] = null;
		}
		var alongWall = _wallNormal.LengthSquared > 0.5f;
		if ( hasInterior )
		{
			var rise = age / (age + 0.88f * _riseTime);
			var spread = age / (age + 0.24f);
			var impulse = (1f - MathX.Clamp( age / 0.50f, 0f, 1f )) * age / (age + 0.038f);
			var radius = (100f + 1190f * spread + 238f * impulse) * _scale * _dustReach;
			var height = (88f + 1772f * rise * _columnHeight + 245f * impulse * _ignitionShape.y) * _scale;
			var driftAge = MathX.Clamp( age, 0f, 45f );
			var drift = _forward * (age * (4f + driftAge * 0.15f) * _scale);
			var offset = _normal * (height * 0.48f) + drift;
			if ( alongWall )
			{
				var margin = radius * (0.28f + 0.15f * rise);
				var openCenter = OffsetFromWall( offset, margin );
				var keepAhead = margin * 0.25f - Vector3.Dot( _wallNormal, openCenter );
				offset = keepAhead > 0f ? openCenter + _wallNormal * keepAhead : openCenter;
			}
			var center = WorldPosition + offset;
			var dissolve = MathX.Clamp( (_duration - age) / (_duration * 0.59f), 0f, 1f );
			var density = 8.4f * MathX.Clamp( age / 0.038f, 0f, 1f ) * dissolve * dissolve;
			_interior.Enabled = _allowed > 0 && density > 0.012f;
			if ( _interior.Enabled )
			{
				SatelliteFxMesh.Smoke( _interior, center, new Vector3( radius, radius, height * 0.5f ),
					new Vector3( 0.125f, 0.112f, 0.101f ), density, height * 0.5f * BottomPadding );
				_interior.Attributes.Set( "PlumeAge", age );
				_interior.Attributes.Set( "GroundMass", MathX.Clamp( (24f - age) / 13f, 0f, 1f ) );
			}
		}
		if ( _variations is null )
		{
			_variations = new Vector3[_preferred];
			_directions = new Vector3[_preferred];
		}
		if ( _variationCount < _allowed )
		{
			for ( var slot = _variationCount; slot < _allowed; slot++ )
			{
				var index = IndexAt( slot );
				var variation = new Vector3( Sample( index, 0 ), Sample( index, 1 ), Sample( index, 2 ) );
				_variations[slot] = variation;
				_directions[slot] = Around( _bearing + index * 137.50776f + variation.y * 21f );
				if ( index < 360 && index % 11 == 0 )
					_directions[slot] = Around( _bearing + (index / 55) * 137.50776f );
			}
			_variationCount = _allowed;
		}
		var origin = WorldPosition;
		for ( var slot = 0; slot < _allowed; slot++ )
		{
			// Interleave the nine studies so every LOD keeps the same silhouette.
			var index = IndexAt( slot );
			var variation = _variations[slot];
			var a = variation.x;
			var b = variation.y;
			var c = variation.z;
			var dir = _directions[slot];
			var ground = index < 360;
			var fire = index >= 680;
			if ( ground && (_layers & 4) == 0 || !ground && !fire && (_layers & 1) == 0 || fire && (_layers & 2) == 0 )
			{
				if ( _slots[slot] is not null ) Retire( slot );
				continue;
			}
			var jet = ground && index % 11 == 0;
			// These early slots survive even the smallest distance LOD. Build a
			// continuous interior behind the smaller, independently rolling lobes.
			var spine = slot == 2 || slot == 7 || slot == 11 || slot == 14;
			var canopy = slot == 4 || slot == 9 || slot == 16 || slot == 19;
			var baseDust = !jet && ground && slot < 36 && a < 0.78f;
			var seq = ground ? index % 3 == 0 || jet ? 5 : 6 : index < 450 ? 3 : index < 570 ? 4 :
				index < 620 ? 2 : index < 646 ? 1 : index < 662 ? 7 : fire ? 0 : 8;
			if ( spine ) seq = 3;
			var birth = ground ? b * (jet ? 0.023f : 0.086f) : fire ? b * 0.085f : seq == 8 ? 3.8f + a * 4f : 0.08f + a * 1.35f;
			var life = jet ? 0.72f + c * 0.78f : ground ? MathX.Clamp( (_duration - birth) * .96f, 0f, 15f + c * 11f ) : fire ?
				(hasInterior ? _ignitionTime * (0.41f + 0.42f * c) : 0.58f + c * 0.72f) : seq == 7 ? 4f + b * 5f : (_duration - birth) * (0.79f + c * 0.21f);
			var t = age - birth;
			var puff = _slots[slot];
			if ( t <= 0f || t >= life )
			{
				if ( puff is not null ) Retire( slot );
				continue;
			}
			var advance = t / (t + (ground ? 0.28f : 1.85f * _riseTime));
			var roll = Rotation.FromYaw( a * 360f + t * (22f + b * 21f) ).Forward;
			float radius, lift, width, aspect;
			Color tint;
			if ( ground )
			{
				var kick = t / (t + 0.042f) * (1f - MathX.Clamp( t / 0.70f, 0f, 1f ));
				radius = (180f + 963f * a) * advance * _dustReach;
				lift = 24f + (46f + 80f * b + roll.y * 21f) * advance;
				width = 95f + (180f + 225f * c) * advance;
				if ( quality >= 2 && _qualityCount < FullCount && !jet ) width += 170f * advance;
				aspect = jet ? 1.4f : 0.60f + 0.46f * b;
				if ( jet )
				{
					var group = index / 55;
					var strand = (index / 11 % 5 + 1) / 5f;
					var reach = age / (age + .24f) * strand;
					radius = (580f + 480f * Sample( group, 1 )) * reach;
					lift = 28f + (350f + 440f * Sample( group, 2 )) * reach * (1.65f - reach);
					width = (68f + 92f * reach) * (1f - strand * .30f);
					aspect = .78f;
				}
				if ( baseDust )
				{
					radius *= 0.60f;
					width += 740f * advance;
					lift += (48f + 32f * b) * advance;
					aspect = 0.68f + 0.18f * b;
				}
				radius += (44f + 196f * a) * kick * _dustReach;
				tint = new Color( 0.235f, 0.201f, 0.165f ) * (0.90f + a * 0.19f);
			}
			else if ( fire )
			{
				radius = (36f + 345f * a) * t / (t + 0.10f);
				lift = 38f + (85f + 430f * b) * t / (t + 0.19f);
				width = 140f + (295f + 155f * c) * t / (t + 0.15f);
				if ( hasInterior )
				{
					// The ignition study only perturbs the hot edge; the volume supplies the flame silhouette.
					var burst = t / (t + 0.055f);
					radius = (65f + 420f * a) * burst * _ignitionShape.x;
					lift = 14f + (34f + 184f * b) * burst * _ignitionShape.y;
					width = 40f + (58f + 65f * c) * burst;
				}
				aspect = 0.85f + c * 0.3f;
				tint = new Color( 2.55f, 1.13f, 0.40f );
			}
			else
			{
				var stem = seq == 3 || seq == 7;
				var elevation = stem ? 100f + a * 1210f : 1230f + b * 460f;
				radius = (stem ? 45f + c * 230f : 100f + a * 530f) * advance;
				lift = 40f + (elevation + roll.y * 62f) * advance * _columnHeight;
				width = 130f + (stem ? 205f + b * 190f : 370f + c * 320f) * advance + t * 3.1f;
				aspect = stem ? 1.18f : 0.86f + c * 0.24f;
				if ( spine )
				{
					var level = slot == 2 ? 0 : slot == 7 ? 1 : slot == 11 ? 2 : 3;
					radius *= 0.26f;
					lift = 35f + (190f + level * 350f + roll.y * 32f) * advance * _columnHeight;
					width += 710f * advance;
				}
				else if ( canopy )
				{
					radius *= 0.55f;
					width += 570f * advance;
				}
				var mixing = MathX.Clamp( lift / 1750f, 0f, 1f );
				var shade = (0.225f - mixing * 0.054f) * (0.92f + b * 0.16f);
				tint = new Color( shade, shade * (0.85f + mixing * 0.06f), shade * (0.71f + mixing * 0.12f) );
			}
			var curl = Vector3.Cross( _normal, dir ) * (roll.y * (ground ? 48f : 88f) * advance);
			var offset = dir * radius + _normal * lift + curl + _forward * (t * (3f + c * 2.2f + MathX.Clamp( t, 0f, 45f ) * 0.17f));
			if ( _fork > 0f && !ground ) offset += _right * ((index % 2 == 0 ? 1f : -1f) * lift * 0.24f * advance);
			offset *= _scale;
			if ( alongWall ) offset = OffsetFromWall( offset, width * _scale * 0.26f );
			var position = origin + offset;
			if ( _envelope is not null )
			{
				var fitted = _envelope.Fit( position, new Vector3( width * _scale, width * aspect * _scale, width * _scale ) * 0.5f );
				if ( fitted is null ) { if ( puff is not null ) Retire( slot ); continue; }
				position = fitted.Center;
				var fittedWidth = fitted.Radius.x < fitted.Radius.z ? fitted.Radius.x : fitted.Radius.z;
				width = fittedWidth * 2f / _scale;
				var horizontalRadius = width * _scale * 0.5f;
				if ( horizontalRadius < 0.001f ) horizontalRadius = 0.001f;
				var fittedAspect = fitted.Radius.y / horizontalRadius;
				if ( fittedAspect < aspect ) aspect = fittedAspect;
			}
			if ( puff is null )
			{
				puff = (fire ? _fire : _smoke).Emit( position, 0f );
				if ( puff is null ) continue;
				_slots[slot] = puff;
			}
			puff.Position = position;
			puff.Size = new Vector3( width, width * aspect, width ) * _scale;
			puff.Angles = new Angles( 0f, 0f, (a - 0.5f) * (ground ? 65f : 110f) + roll.y * 13f + t * (b - 0.5f) * 4.5f );
			puff.Sequence = seq;
			var phase = fire ? c * 0.13f + 0.82f * t / life : 0.06f + c * 0.15f + advance * 0.34f + t / life * 0.41f;
			if ( spine || canopy || baseDust )
			{
				var mature = 0.20f + c * 0.10f + advance * 0.045f;
				var dispersal = MathX.Clamp( (t / life - 0.46f) / 0.54f, 0f, 1f );
				phase = mature + (0.90f - mature) * dispersal;
			}
			puff.SequenceTime = new Vector3( 0f, MathX.Clamp( phase, 0f, 0.97f ), 0f );
			puff.Color = tint;
			var fadeIn = MathX.Clamp( t / (ground ? 0.075f : fire ? 0.065f : 0.38f), 0f, 1f );
			var fadeOut = MathX.Clamp( (life - t) / (life * 0.52f), 0f, 1f );
			var opacity = seq == 8 ? 0.24f : fire || seq == 7 ? 0.66f : ground && !baseDust ? 0.84f : 1f;
			if ( hasInterior ) opacity *= jet ? 0.72f : fire ? 0.14f : ground ? 0.17f : 0.16f;
			puff.Alpha = fadeIn * fadeOut * opacity;
		}
	}

	private bool HasWallAt( Vector3 point )
	{
		var hit = Scene.Trace.Ray( point + _wallNormal * 44f, point - _wallNormal * 20f )
			.WithoutTags( "player", "trigger", "satellite_fx", "sky" ).Run();
		return hit.Hit && !hit.StartedSolid && Vector3.Dot( hit.Normal, _wallNormal ) > 0.88f &&
			(hit.EndPosition - point).LengthSquared < 20f * 20f;
	}

	private float WallEdge( Vector3 direction )
	{
		var solid = 0f;
		var open = 2400f * _scale;
		var origin = WorldPosition;
		if ( HasWallAt( origin + direction * open ) ) return open;
		for ( var i = 0; i < 8; i++ )
		{
			var midpoint = (solid + open) * 0.5f;
			if ( HasWallAt( origin + direction * midpoint ) ) solid = midpoint;
			else open = midpoint;
		}
		return (solid + open) * 0.5f;
	}

	private Vector3 OffsetFromWall( Vector3 offset, float clearance )
	{
		var distance = Vector3.Dot( _wallNormal, offset );
		if ( distance >= clearance ) return offset;
		var height = Vector3.Dot( _wallUp, offset ) - _wallEdges.x;
		var along = Vector3.Dot( _forward, offset );
		var side = along >= 0f ? along - _wallEdges.z : -along - _wallEdges.y;
		var overRoof = SmoothEdge( (height + 76f * _scale) / (228f * _scale) );
		var aroundSide = 0.38f * SmoothEdge( side / (304f * _scale) );
		var influence = 1f - (overRoof > aroundSide ? overRoof : aroundSide);
		var deficit = clearance - distance;
		return offset + _wallNormal * ((deficit + deficit * deficit / (deficit + clearance) * 0.24f) * influence);
	}

	private static float SmoothEdge( float fraction )
	{
		var t = MathX.Clamp( fraction, 0f, 1f );
		return t * t * (3f - 2f * t);
	}
}
