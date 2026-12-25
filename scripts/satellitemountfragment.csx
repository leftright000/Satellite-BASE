using Sandbox;

// Visual copies survive removal of the chair. Never carry the mount's interaction,
// damage receiver, physics or networking over to the loose pieces.
public sealed class SatelliteMountFragment : Component
{
	private Vector3 _center, _offset, _half, _size, _speed, _spin, _normal;
	private float _radius, _born;
	private int _bounces;

	internal static void Scatter( GameObject mount, Vector3 origin )
	{
		int available = SatelliteVfxSettings.GetQuality() < 2 ? 3 : 7;
		int room = 48;
		foreach ( var part in mount.Scene.GetAllComponents<SatelliteMountFragment>() )
			if ( --room <= 0 ) return;
		foreach ( var mesh in mount.GetComponentsInChildren<ModelRenderer>( true ) )
		{
			if ( !mesh.Enabled || !mesh.GameObject.Enabled || !mesh.Model.IsValid() || mesh.Model.IsError ) continue;
			string name = mesh.GameObject.Name;
			if ( !(name.StartsWith( "gun_" ) || name.StartsWith( "yaw_" ) || name.StartsWith( "tube_" ) ||
				name.StartsWith( "base_" ) || name.StartsWith( "feed_" ) || name.EndsWith( "_lid" ) ||
				name.EndsWith( "_insert" ) || name.EndsWith( "_slide" ) ||
				name is "mx_shield" or "carriage" or "fork" or "barrel" or "slide" or "how_throat") ) continue;
			Vector3 size = mesh.Model.Bounds.Size * mesh.WorldScale.Abs();
			if ( size.LengthSquared < 12f || size.LengthSquared > 530f * 530f ) continue;
			var obj = new GameObject( true, "Mount fragment" );
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			obj.NetworkMode = NetworkMode.Never;
			obj.Tags.Add( "satellite_fx" );
			var copy = obj.AddComponent<ModelRenderer>();
			copy.Model = mesh.Model;
			copy.MaterialOverride = mesh.MaterialOverride;
			copy.Tint = mesh.Tint;
			var piece = obj.AddComponent<SatelliteMountFragment>();
			piece.Launch( mesh, origin, size * .5f );
			if ( --room <= 0 || --available <= 0 ) break;
		}
	}

	private void Launch( ModelRenderer mesh, Vector3 origin, Vector3 half )
	{
		_born = Time.Now;
		WorldRotation = mesh.WorldRotation;
		_size = WorldScale = mesh.WorldScale;
		WorldPosition = mesh.WorldPosition;
		_half = half;
		_radius = MathX.Clamp( half.x < half.y ? half.x : half.y, .6f, 6f );
		if ( half.z < _radius ) _radius = MathX.Clamp( half.z, .6f, 6f );
		_offset = mesh.Model.Bounds.Center * _size;
		_center = WorldPosition + WorldRotation * _offset;
		var radial = Rotation.FromYaw( Game.Random.Float( 0, 360 ) ).Forward;
		float lightness = MathX.Clamp( 1.1f - half.Length * .009f, .34f, 1f );
		_speed = (( _center - origin ).WithZ( 0 ).Normal * 111f + radial * 153f + Vector3.Up * Game.Random.Float( 173, 343 )) * lightness;
		_spin = new Vector3( Game.Random.Float( -308, 308 ), Game.Random.Float( -450, 450 ), Game.Random.Float( -408, 408 ) ) * lightness;
	}

	protected override void OnUpdate()
	{
		float age = Time.Now - _born;
		if ( age > 5.2f ) { GameObject.Destroy(); return; }
		float dt = MathX.Clamp( Time.Delta, 0f, .09f );
		if ( _bounces < 3 )
		{
			var next = _center + (_speed + Scene.PhysicsWorld.Gravity * (.5f * dt)) * dt;
			_speed += Scene.PhysicsWorld.Gravity * dt;
			WorldRotation *= new Angles( _spin.x * dt, _spin.y * dt, _spin.z * dt ).ToRotation();
			var tr = Scene.Trace.Sphere( _radius, _center, next ).IgnoreDynamic()
				.WithoutTags( "player", "trigger", "satellite_fx" ).Run();
			if ( tr.StartedSolid )
			{
				// Mount bases can be embedded in the ground at the time of the hit.
				var pad = Vector3.Up * (_radius * 2f + 2f);
				tr = Scene.Trace.Ray( _center + pad, _center - pad ).IgnoreDynamic()
					.WithoutTags( "player", "trigger", "satellite_fx" ).Run();
				if ( !tr.Hit || tr.StartedSolid ) { GameObject.Destroy(); return; }
				_center = tr.HitPosition + tr.Normal * (_radius + .5f);
				return;
			}
			if ( tr.Hit )
			{
				_normal = tr.Normal;
				float approach = Vector3.Dot( _speed, tr.Normal );
				_speed = (_speed - tr.Normal * approach) * .53f - tr.Normal * (approach * .31f);
				_spin *= -.42f;
				_center = tr.EndPosition + tr.Normal * .45f;
				if ( tr.Normal.z > .48f && (++_bounces >= 3 || approach > -65f) )
				{
					_bounces = 3;
					_center = tr.HitPosition;
				}
			}
			else _center = next;
		}
		float scale = MathX.Clamp( (5.2f - age) / .56f, 0f, 1f );
		var c = _center;
		if ( _bounces == 3 )
		{
			var forward = WorldRotation.Forward - _normal * Vector3.Dot( _normal, WorldRotation.Forward );
			if ( forward.LengthSquared < .01f ) forward = Vector3.Cross( _normal, Vector3.Left );
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( forward.Normal, _normal ), MathX.Clamp( dt * 14f, 0f, 1f ) );
			c += _normal * (Vector3.Dot( (WorldRotation.Inverse * _normal).Abs(), _half ) * scale);
		}
		WorldScale = _size * scale;
		WorldPosition = c - WorldRotation * (_offset * scale);
	}
}
