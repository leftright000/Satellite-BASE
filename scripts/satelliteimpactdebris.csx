using Sandbox;

public sealed class SatelliteImpactDebris : Component
{
	internal const int RockSlots = 14;
	private const int PathNodes = 640;
	private const int SimulationSteps = 192;
	private const float StepTime = 1f / 60f;
	private readonly ModelRenderer[] _rocks = new ModelRenderer[RockSlots];
	private readonly Vector3[] _sizes = new Vector3[RockSlots];
	private readonly Color[] _tints = new Color[RockSlots];
	private readonly float[] _radii = new float[RockSlots];
	private readonly float[] _flightTimes = new float[RockSlots];
	private readonly float[] _endAges = new float[RockSlots];
	private readonly float[] _motionEnds = new float[RockSlots];
	private readonly float[] _yawSpeeds = new float[RockSlots];
	private readonly float[] _pitchSpeeds = new float[RockSlots];
	// Flat arrays also work in Breen. Collision knots sit between the fixed steps,
	// so sampling never interpolates straight across a bounce or through a wall.
	private readonly Vector3[] _pathPositions = new Vector3[RockSlots * PathNodes];
	private readonly float[] _pathAges = new float[RockSlots * PathNodes];
	private readonly int[] _pathCounts = new int[RockSlots];
	private Vector3 _origin;
	private Vector3 _normal;
	private Vector3 _tangent;
	private Vector3 _across;
	private Vector3 _gravity;
	private Vector3 _modelCenter;
	private float _scale;
	private float _seed;
	private int _rockCount;
	private bool _emberMode;
	private TimeSince _age;
	internal int RockCount => _emberMode ? 0 : _rockCount;

	internal void Configure( Vector3 normal, float impactSize, SatelliteFx effect, bool fullVolume, float age )
	{
		Initialize( normal, impactSize, age, false );
		if ( impactSize <= 0f || age >= 8.2f ) return;
		var model = Model.Load( "models/satellite_support/fx/impact_rubble.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		_modelCenter = model.Bounds.Center;
		_rockCount = fullVolume ? effect == SatelliteFx.BombImpact ? 10 : 7 : 4;
		for ( var i = 0; i < _rockCount; i++ )
		{
			var shape = Variation( i, 0 );
			var diameter = _scale * (1.6f + 4.4f * shape * shape);
			_sizes[i] = new Vector3( diameter * (0.70f + Variation( i, 1 ) * 0.40f),
				diameter * (0.65f + Variation( i, 2 ) * 0.35f), diameter * (0.48f + Variation( i, 3 ) * 0.24f) );
			// Enclose the existing irregular mesh at every tumble angle.
			_radii[i] = (_sizes[i] * model.Bounds.Size).Length * 0.5f + 0.025f;
			var shade = 0.52f + Variation( i, 4 ) * 0.25f;
			_tints[i] = new Color( shade, shade * 0.95f, shade * 0.89f );
			_endAges[i] = 2.65f + Variation( i, 5 ) * 0.50f;
			BuildPath( i );
			if ( _pathCounts[i] == 0 || age >= _endAges[i] ) continue;
			var part = Part( "Ballistic rubble chip" );
			var renderer = part.Components.Create<ModelRenderer>( true );
			renderer.Enabled = false;
			renderer.Model = model;
			_rocks[i] = renderer;
		}
		// Dust may sample this component immediately after Configure, before Update.
		UpdateFragments( (float)_age );
	}

	internal void ConfigureEmbers( Vector3 normal, float impactSize, int count, float age )
	{
		Initialize( normal, impactSize, age, true );
		if ( impactSize <= 0f || age >= 0.8f ) return;
		_rockCount = count < 0 ? 0 : count > RockSlots ? RockSlots : count;
		for ( var i = 0; i < _rockCount; i++ )
		{
			var diameter = MathX.Clamp( _scale * (0.65f + Variation( i, 0 ) * 0.70f), 0.45f, 1.6f );
			_sizes[i] = new Vector3( diameter, diameter * 0.88f, diameter * 0.92f );
			_radii[i] = diameter * 0.55f;
			_endAges[i] = 0.30f + Variation( i, 5 ) * 0.48f;
			BuildPath( i );
			if ( _pathCounts[i] == 0 || age >= _endAges[i] ) continue;
			_rocks[i] = SatelliteFxMesh.AddGlow( Part( "Brief impact spark" ) );
		}
		UpdateFragments( (float)_age );
	}

	private void Initialize( Vector3 normal, float impactSize, float age, bool embers )
	{
		for ( var i = 0; i < RockSlots; i++ )
		{
			if ( _rocks[i].IsValid() ) _rocks[i].GameObject.Destroy();
			_rocks[i] = null;
			_pathCounts[i] = 0;
			_flightTimes[i] = 0f;
		}
		_rockCount = 0;
		_emberMode = embers;
		_age = age > 0f ? age : 0f;
		_origin = WorldPosition;
		_normal = normal.LengthSquared > 0.5f ? normal.Normal : Vector3.Up;
		var reference = _normal.z * _normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
		_tangent = Vector3.Cross( _normal, reference ).Normal;
		_across = Vector3.Cross( _normal, _tangent ).Normal;
		_seed = _origin.x * 0.43f + _origin.y * 0.31f + _origin.z * 0.17f;
		for ( var i = 0; i < RockSlots; i++ )
		{
			_yawSpeeds[i] = 110f + Variation( i, 0 ) * 300f;
			_pitchSpeeds[i] = 95f + Variation( i, 1 ) * 230f;
		}
		_scale = MathX.Clamp( impactSize / 205f, 0.40f, 1.5f );
		_gravity = Scene.PhysicsWorld.Gravity;
		_modelCenter = Vector3.Zero;
	}

	private void BuildPath( int index )
	{
		var radius = _radii[index];
		var direction = DirectionAt( index );
		var source = _origin + _normal * (radius + 0.12f);
		var position = source + direction * (_scale * (1.2f + Variation( index, 6 ) * 4f)) +
			_normal * (0.5f + Variation( index, 7 ) * 2f);
		var clearance = Scene.Trace.Sphere( radius, source, position ).IgnoreDynamic()
			.WithoutTags( "player", "npc", "ragdoll", "sky", "trigger", "satellite_fx" ).Run();
		// Never rescue an overlapping launch by moving it across nearby geometry.
		if ( clearance.StartedSolid ) return;
		if ( clearance.Hit ) position = clearance.EndPosition + clearance.Normal * 0.02f;
		var velocity = direction * (_scale * (65f + Variation( index, 1 ) * 200f)) +
			_normal * (_scale * (105f + Variation( index, 2 ) * 195f)) +
			Vector3.Up * (_scale * (15f + Variation( index, 3 ) * 65f));
		if ( _emberMode ) velocity *= 0.76f;
		if ( clearance.Hit )
		{
			var inward = Vector3.Dot( velocity, clearance.Normal );
			if ( inward < 0f ) velocity -= clearance.Normal * inward;
		}
		var time = 0f;
		var airLife = _endAges[index];
		_flightTimes[index] = -1f;
		_motionEnds[index] = airLife;
		StorePath( index, time, position );
		for ( var step = 0; step < SimulationSteps && time < airLife; step++ )
		{
			var stepEnd = MathX.Clamp( (step + 1) * StepTime, 0f, _endAges[index] );
			var remaining = stepEnd - time;
			for ( var contact = 0; contact < 2 && remaining > 0.00001f; contact++ )
			{
				var next = position + velocity * remaining + _gravity * (0.5f * remaining * remaining);
				var hit = Scene.Trace.Sphere( radius, position, next ).IgnoreDynamic()
					.WithoutTags( "player", "npc", "ragdoll", "sky", "trigger", "satellite_fx" ).Run();
				if ( hit.StartedSolid )
				{
					// Keep the last clear point, then fade; do not teleport out of a solid.
					_endAges[index] = time + 0.12f;
					_motionEnds[index] = time;
					if ( _flightTimes[index] < 0f ) _flightTimes[index] = time;
					return;
				}
				if ( !hit.Hit )
				{
					position = next;
					velocity += _gravity * remaining;
					time = stepEnd;
					StorePath( index, time, position );
					remaining = 0f;
					continue;
				}
				var distance = (next - position).Length;
				var fraction = distance > 0.00001f ? MathX.Clamp( (hit.EndPosition - position).Length / distance, 0f, 1f ) : 0f;
				var travelTime = remaining * fraction;
				velocity += _gravity * travelTime;
				time += travelTime;
				position = hit.EndPosition + hit.Normal * 0.02f;
				StorePath( index, time, position );
				if ( _flightTimes[index] < 0f ) _flightTimes[index] = time;
				var inwardSpeed = Vector3.Dot( velocity, hit.Normal );
				var tangentVelocity = velocity - hit.Normal * inwardSpeed;
				var bounce = 0.16f + Variation( index, 4 ) * 0.12f;
				velocity = tangentVelocity * (0.56f + Variation( index, 6 ) * 0.12f);
				if ( inwardSpeed < 0f ) velocity -= hit.Normal * (inwardSpeed * bounce);
				if ( _emberMode )
				{
					_endAges[index] = MathX.Clamp( time + 0.055f, 0f, _endAges[index] );
					stepEnd = MathX.Clamp( stepEnd, 0f, _endAges[index] );
				}
				var supported = _gravity.LengthSquared > 1f && Vector3.Dot( hit.Normal, -_gravity.Normal ) > 0.5f;
				if ( supported && velocity.LengthSquared < 35f * 35f )
				{
					_motionEnds[index] = time;
					if ( !_emberMode ) _endAges[index] = 5.1f + Variation( index, 7 ) * 3f;
					return;
				}
				remaining = stepEnd - time;
			}
			if ( remaining > 0.00001f )
			{
				// A tight corner exhausted this step's contacts. Hold at the clear
				// contact instead of applying an unchecked remainder through a wall.
				velocity += _gravity * remaining;
				time = stepEnd;
				StorePath( index, time, position );
			}
			if ( time >= _endAges[index] ) break;
		}
		_motionEnds[index] = time;
		if ( _flightTimes[index] < 0f ) _flightTimes[index] = time;
	}

	private void StorePath( int index, float age, Vector3 position )
	{
		var count = _pathCounts[index];
		// 192 steps * (two collisions + one end knot) + the launch fit in 640.
		if ( count >= PathNodes ) return;
		var slot = index * PathNodes + count;
		_pathPositions[slot] = position;
		_pathAges[slot] = age;
		_pathCounts[index] = count + 1;
	}

	internal float FlightTime( int index ) => index >= 0 && index < _rockCount ? _flightTimes[index] : 0f;

	internal Vector3 SampleFlight( int index, float age )
	{
		if ( index < 0 || index >= _rockCount || _pathCounts[index] == 0 ) return _origin;
		var offset = index * PathNodes;
		var first = 0;
		var last = _pathCounts[index] - 1;
		if ( age <= 0f ) return _pathPositions[offset];
		if ( age >= _pathAges[offset + last] ) return _pathPositions[offset + last];
		while ( last - first > 1 )
		{
			var middle = (first + last) / 2;
			if ( _pathAges[offset + middle] <= age ) first = middle;
			else last = middle;
		}
		var duration = _pathAges[offset + last] - _pathAges[offset + first];
		var progress = duration > 0.00001f ? MathX.Clamp( (age - _pathAges[offset + first]) / duration, 0f, 1f ) : 1f;
		return Vector3.Lerp( _pathPositions[offset + first], _pathPositions[offset + last], progress );
	}

	protected override void OnUpdate() => UpdateFragments( (float)_age );

	private void UpdateFragments( float age )
	{
		for ( var i = 0; i < _rockCount; i++ )
		{
			var rock = _rocks[i];
			if ( !rock.IsValid() ) continue;
			var life = _endAges[i];
			if ( age >= life )
			{
				rock.Enabled = false;
				rock.GameObject.Destroy();
				_rocks[i] = null;
				continue;
			}
			var fadeTime = _emberMode ? MathX.Clamp( life * 0.5f, 0.001f, 0.16f ) : MathX.Clamp( life * 0.45f, 0.001f, 0.85f );
			var fade = MathX.Clamp( (life - age) / fadeTime, 0f, 1f );
			fade = fade * fade * (3f - 2f * fade);
			var spinTime = MathX.Clamp( age, 0f, _motionEnds[i] );
			var firstFlight = MathX.Clamp( spinTime, 0f, _flightTimes[i] );
			spinTime = firstFlight + (spinTime - firstFlight) * 0.20f;
			rock.WorldRotation = Rotation.FromYaw( _seed + i * 71f + spinTime * _yawSpeeds[i] ) *
				Rotation.FromPitch( i * 43f + spinTime * _pitchSpeeds[i] );
			var position = SampleFlight( i, age );
			if ( _emberMode )
			{
				rock.WorldPosition = position;
				SatelliteFxMesh.Glow( rock, _sizes[i] * (0.70f + fade * 0.30f),
					new Vector3( 1f, 0.56f + Variation( i, 4 ) * 0.18f, 0.20f ), fade * fade * 0.85f );
			}
			else
			{
				var size = _sizes[i] * fade;
				rock.GameObject.LocalScale = size;
				rock.WorldPosition = position - rock.WorldRotation * (_modelCenter * size);
				var tint = _tints[i];
				rock.Tint = new Color( tint.r, tint.g, tint.b, fade );
			}
			rock.Enabled = fade > 0f;
		}
	}

	private float Variation( int index, int channel ) =>
		(Rotation.FromYaw( _seed + index * (73.37f + channel * 17.13f) + channel * 91.71f ).Forward.y + 1f) * 0.5f;

	private Vector3 DirectionAt( int index )
	{
		var polar = Rotation.FromYaw( _seed + index * 137.50776f + Variation( index, 3 ) * 37f ).Forward;
		return _tangent * polar.x + _across * polar.y;
	}

	private GameObject Part( string name )
	{
		var part = new GameObject( GameObject, true, name );
		part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		part.Tags.Add( "satellite_fx" );
		return part;
	}
}
