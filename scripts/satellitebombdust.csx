using Sandbox;

// SatellitePyroImpact owns the persistent plume and ground dust. This component
// only places the short dust trails left by moving rubble.
public sealed class SatelliteBombDust : Component
{
	internal const float TrailDuration = 5f;
	private const int TrailSamples = 10;
	private const int TrailCapacity = SatelliteImpactDebris.RockSlots * TrailSamples;
	private const float TrailInterval = 0.125f;
	private readonly Particle[] _trailPuffs = new Particle[TrailCapacity];
	private readonly SatelliteEffectEnvelope[] _trailSpaces = new SatelliteEffectEnvelope[TrailCapacity];
	private int _trailRequested, _trailAllowed;
	private ParticleEffect _trails;
	private SatelliteImpactDebris _debris;
	private Vector3 _origin;
	private Vector3 _normal;
	private Vector3 _drift;
	private float _scale;
	private float _duration;
	private float _nextProbe;
	private float _nextUpdate;
	private int _updateQuality = -1;
	private TimeSince _age;

	internal void Configure( Vector3 normal, float size, float duration, bool full, float age, SatelliteImpactDebris debris )
	{
		Clear();
		_age = age;
		_duration = MathX.Clamp( duration, 0f, TrailDuration );
		if ( size <= 0f || age >= _duration ) return;
		_origin = WorldPosition;
		_normal = normal.LengthSquared > 0.5f ? normal.Normal : Vector3.Up;
		_scale = size / 205f * (full ? 1f : 0.70f);
		if ( !debris.IsValid() || debris.RockCount == 0 ) return;
		_debris = debris;
		var reference = _normal.z * _normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
		var tangent = Vector3.Cross( _normal, reference ).Normal;
		var across = Vector3.Cross( _normal, tangent ).Normal;
		var bearing = _origin.x * 0.19f + _origin.y * 0.31f + _origin.z * 0.11f;
		var dir = Rotation.FromYaw( bearing + 85f ).Forward;
		_drift = tangent * dir.x + across * dir.y;
		var texture = Texture.Load( "textures/satellite_support/bomb_dust.png" );
		if ( texture is null || !texture.IsValid ) texture = Texture.Load( "textures/satellite_support/impact_smoke.png" );
		if ( texture is null || !texture.IsValid ) return;
		_trails = SatelliteImpactSmoke.CreateEmitter( GameObject, "Rubble smoke trails", texture, TrailCapacity, _duration );
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		UpdateCloud( age );
	}

	internal int Request()
	{
		_trailRequested = 0;
		if ( !_trails.IsValid() || !_debris.IsValid() || (float)_age >= _duration ) return 0;
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality < 2 ) return 0;
		var camera = Scene.Camera;
		var distance = camera.IsValid() ? (camera.WorldPosition - _origin).LengthSquared : 0f;
		var count = quality == 2 ? TrailCapacity * 3 / 4 : TrailCapacity;
		_trailRequested = distance > 9500f * 9500f ? count / 8 : distance > 4800f * 4800f ? count / 3 : count;
		return _trailRequested;
	}

	internal void ApplyBudget( int total, int budget )
	{
		var trailAllowed = total <= budget ? _trailRequested : _trailRequested * budget / total;
		if ( trailAllowed == _trailAllowed ) return;
		_trailAllowed = trailAllowed;
		for ( var slot = 0; slot < TrailCapacity; slot++ )
			if ( slot * 17 % TrailCapacity >= _trailAllowed ) RetireTrail( slot );
	}

	protected override void OnUpdate()
	{
		if ( !_trails.IsValid() ) return;
		var age = (float)_age;
		if ( age >= _duration || !_debris.IsValid() ) { Clear(); return; }
		var quality = SatelliteVfxSettings.GetQuality();
		if ( quality != _updateQuality )
		{
			_updateQuality = quality;
			_nextUpdate = 0f;
			Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
		}
		if ( age < _nextUpdate ) return;
		_nextUpdate = age + (quality == 2 ? .04f : 0f);
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
		UpdateCloud( age );
	}

	private void UpdateCloud( float age )
	{
		if ( !_trails.IsValid() ) return;
		if ( age >= _duration || !_debris.IsValid() ) { Clear(); return; }
		// Validate the whole pool before Emit can reuse a particle held by a later slot.
		for ( var slot = 0; slot < TrailCapacity; slot++ )
			if ( _trailPuffs[slot] is not null && !Owns( _trails, _trailPuffs[slot] ) ) _trailPuffs[slot] = null;
		var probe = age >= _nextProbe;
		if ( probe ) _nextProbe = age + 0.28f;
		for ( var rock = 0; rock < SatelliteImpactDebris.RockSlots; rock++ )
		{
			var flight = rock < _debris.RockCount ? _debris.FlightTime( rock ) : 0f;
			for ( var segment = 0; segment < TrailSamples; segment++ )
			{
				var birth = (segment + 1) * TrailInterval;
				var slot = rock * TrailSamples + segment;
				if ( slot * 17 % TrailCapacity >= _trailAllowed || birth >= flight || birth > age )
				{ RetireTrail( slot ); continue; }
				var time = age - birth;
				var shape = Variation( slot, 1 );
				var opacity = SatelliteImpactSmoke.Fade( time, 2f + shape * 1.5f, 0.12f, 0.23f ) * 0.42f;
				if ( opacity <= 0f ) { RetireTrail( slot ); continue; }
				var from = _debris.SampleFlight( rock, birth );
				var spread = SatelliteImpactSmoke.DragTravel( time, 0.54f );
				var width = (27f + 54f * spread) * _scale;
				var position = from + (_normal * 36f + _drift * 7f) * (time * _scale);
				var extent = new Vector3( width, width, 0f ).Length * 0.5f;
				if ( _trailSpaces[slot] is null ) _trailSpaces[slot] = new SatelliteEffectEnvelope();
				var fit = FitParcel( _trailSpaces[slot], position, extent, probe );
				if ( fit is null ) { RetireTrail( slot ); continue; }
				width *= MathX.Clamp( fit.Radius.x / extent, 0f, 1f );
				var particle = _trailPuffs[slot] ?? _trails.Emit( fit.Center, 0f );
				if ( particle is null ) continue;
				_trailPuffs[slot] = particle;
				particle.Position = fit.Center;
				particle.Size = new Vector3( width, width, width );
				particle.Angles = new Angles( 0f, 0f, slot * 37f );
				particle.Color = new Color( 0.37f, 0.34f, 0.30f );
				particle.Alpha = opacity;
			}
		}
	}

	private SatelliteEffectFit FitParcel( SatelliteEffectEnvelope space, Vector3 wanted, float extent, bool probe )
	{
		if ( extent <= 0f ) return null;
		var radius = Vector3.One * extent;
		var lo = wanted - radius;
		var hi = wanted + radius;
		// Compare with the requested coverage, not the floor-clipped bounds.
		var cacheTolerance = 16f * _scale;
		if ( !space.Open || probe || lo.x < space.RequestedMin.x - cacheTolerance ||
			lo.y < space.RequestedMin.y - cacheTolerance || lo.z < space.RequestedMin.z - cacheTolerance ||
			hi.x > space.RequestedMax.x + cacheTolerance || hi.y > space.RequestedMax.y + cacheTolerance ||
			hi.z > space.RequestedMax.z + cacheTolerance )
			space.Probe( Scene, _origin + _normal * 3f, wanted, radius );
		var fit = space.Fit( wanted, radius );
		if ( fit is null ) return null;
		var fitted = fit.Radius.x < fit.Radius.y ? fit.Radius.x : fit.Radius.y;
		if ( fit.Radius.z < fitted ) fitted = fit.Radius.z;
		var compression = MathX.Clamp( fitted / extent, 0f, 1f );
		if ( compression < 0.06f ) return null;
		fitted = extent * compression;
		// This full billboard bound catches a collider moved into a cached fit,
		// including the floor. A center ray cannot establish that it is clear.
		if ( !Empty( fit.Center, fitted ) ) return null;
		fit.Radius = Vector3.One * fitted;
		return fit;
	}

	private bool Empty( Vector3 center, float radius )
	{
		var half = Vector3.One * (radius + 0.35f);
		var trace = Scene.Trace.Box( new BBox( -half, half ), center, center + Vector3.Up * 0.001f )
			.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
		return !trace.StartedSolid && !trace.Hit;
	}

	private bool Owns( ParticleEffect owner, Particle particle )
	{
		return owner.IsValid() && owner.Particles.Contains( particle );
	}

	private void RetireTrail( int slot )
	{
		var particle = _trailPuffs[slot];
		if ( particle is not null && Owns( _trails, particle ) ) _trails.Terminate( particle );
		_trailPuffs[slot] = null;
	}

	private void Clear()
	{
		for ( var slot = 0; slot < TrailCapacity; slot++ )
		{
			RetireTrail( slot );
			_trailSpaces[slot] = null;
		}
		if ( _trails.IsValid() ) _trails.GameObject.Destroy();
		_trails = null;
		_debris = null;
		_trailRequested = _trailAllowed = 0;
		_nextProbe = 0f;
		_nextUpdate = 0f;
		_updateQuality = -1;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	protected override void OnDisabled()
	{
		if ( _trails.IsValid() ) _trails.Clear();
		for ( var slot = 0; slot < TrailCapacity; slot++ ) _trailPuffs[slot] = null;
		_trailAllowed = 0;
		_nextProbe = 0f;
		_nextUpdate = 0f;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	protected override void OnEnabled()
	{
		_nextProbe = 0f;
		_nextUpdate = 0f;
		if ( !_trails.IsValid() ) return;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
		Scene.Get<SatelliteStrikeSystem>()?.RefreshPyroBudget();
	}

	protected override void OnDestroy() => Clear();

	private static float Variation( int index, int channel )
	{
		var value = index + 29 * channel + 1;
		return (value * value * 29 + value * (73 + 19 * channel)) % 509 / 508f;
	}
}
