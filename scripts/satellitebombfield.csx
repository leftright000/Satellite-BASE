using Sandbox;
using System.Collections.Generic;
using Sandbox.Npcs;

// Index order also defines the power labels on the spawn cards.
public enum StBomb { Flash, Smoke, Flare, Wave, Shard, Blast, Emp, Vortex, Cluster, Napalm, Quake, Pressure, Frost, Storm }

public sealed class SatelliteBombField : Component
{
	[Property] public int Variant { get; set; }
	[Property] public float StartedAt { get; set; }
	[Property] public Vector3 Surface { get; set; }
	internal StBomb Kind => (StBomb)Variant;
	internal float Life => Kind switch {
		StBomb.Flash => 2.1f, StBomb.Smoke => 17f, StBomb.Flare => 11f, StBomb.Wave => 2.5f,
		StBomb.Shard => 3.1f, StBomb.Blast => 5.1f, StBomb.Emp => 6f, StBomb.Vortex => CollapseAt + 2.05f,
		StBomb.Cluster => 4.5f, StBomb.Napalm => 16f, StBomb.Quake => 5f, StBomb.Pressure => 6f,
		StBomb.Frost => 8f, StBomb.Storm => 6.6f, _ => 1f };
	// Shared footprint for gameplay, secondary impacts and the local rendering layers.
	// The centre damage and the count of projectiles remain specific to each card.
	internal const float FireScale = 1.7f;
	internal float ReachScale => Kind switch {
		StBomb.Flash or StBomb.Flare or StBomb.Frost => 1.65f,
		StBomb.Wave or StBomb.Shard or StBomb.Cluster or StBomb.Pressure or StBomb.Storm => 1.7f,
		StBomb.Napalm => FireScale,
		StBomb.Blast or StBomb.Vortex => 1.75f,
		StBomb.Smoke => 1.8f,
		StBomb.Emp or StBomb.Quake => 1.9f,
		_ => 1f };
	internal float SiteRadius => (Kind==StBomb.Cluster ? 475f : 640f) * ReachScale;
	internal float Range => ReachScale * (Kind switch {
		StBomb.Flash => 465f, StBomb.Smoke => 315f, StBomb.Flare => 810f, StBomb.Wave => 785f,
		StBomb.Shard => 820f, StBomb.Blast => 1420f, StBomb.Emp => 730f, StBomb.Vortex => 1140f,
		StBomb.Cluster => 1130f, StBomb.Napalm => 620f, StBomb.Quake => 1620f, StBomb.Pressure => 2040f,
		StBomb.Frost => 1290f, StBomb.Storm => 1400f, _ => 0f });
	internal string SoundKey => Kind.ToString().ToLowerInvariant();
	internal float Age => Time.Now - StartedAt;
	internal Vector3 SmokeBase => WorldPosition + Vector3.Left * (Age * 6f);
	internal Vector3 FlareLocation( float t )
	{
		float q=Unit(t/.65f);
		float rise=q*(2f-q);
		var drift=Vector3.Left*(t*11f+Rotation.FromYaw(t*97f).Forward.y*7f)
			+Vector3.Forward*(11f*Rotation.FromYaw(t*75f).Forward.y);
		return WorldPosition+(FlareTop-WorldPosition)*rise*(1f-t*.6f/Life)+drift*rise*CanopyScale;
	}

	internal bool Illuminates( Vector3 point )
	{
		if ( Kind!=StBomb.Flare || Age<.28f || Age>Life-.46f ) return false;
		var light=FlareLocation(Age);
		return (point-light).LengthSquared<Range*Range && Clear(light,point);
	}

	// A glancing view through thin smoke should not block an entire sightline.
	internal bool Masks( Vector3 eye, Vector3 target )
	{
		if ( Kind==StBomb.Flash && Age>0f && Age<1.6f && Inside(eye) )
			return Vector3.Dot((WorldPosition-eye).Normal,(target-eye).Normal)>.45f;
		if ( Kind != StBomb.Smoke || Age <= .1f || Age >= Life ) return false;
		float grow = MathX.Clamp( Age / 2.63f, 0f, 1f );
		float k = .052f + .948f * grow * (2f - grow);
		float opacity = MathX.Clamp( (Life - Age) / 4.3f, 0f, 1f );
		var center = SmokeBase + Vector3.Up * (104f*k*ReachScale);
		var scale = new Vector3( 440f, 393f, 195f ) * (k*ReachScale);
		var inv=WorldRotation.Inverse;
		var ray = (inv*(target-eye)) / scale;
		var p = (inv*(center-eye)) / scale;
		float q = Vector3.Dot(ray,p)/(ray.LengthSquared+.00001f);
		float depth=1f-(p-ray*q).LengthSquared;
		if ( depth<=0f ) return false;
		// Newton steps on [0,1] avoid depending on optional math intrinsics in Breen.
		float half=1f;
		for ( int i=0; i<4; ++i ) half=.5f*(half+depth/half);
		float chord=half/(ray.Length+.00001f);
		float thickness=(Unit(q+chord)-Unit(q-chord))*(target-eye).Length;
		return thickness*opacity*depth>66f;
	}
	internal readonly Vector3[] Sites = new Vector3[12];
	internal int Count;
	internal readonly float[] ClusterRise = new float[8];
	internal Vector3 FlareTop;
	internal float CanopyScale;
	internal readonly Vector3[] Leaders = new Vector3[5];
	private int _step;
	private float _next;
	private bool _built;
	private SatelliteBombDisplay _display;

	internal static bool Release( GameObject source, int index, Vector3 contact, Vector3 normal, Vector3 velocity, GameObject target )
	{
		if ( !Networking.IsHost || !source.IsValid() || index < 0 || index > (int)StBomb.Storm ) return false;
		using var scope = source.Scene.Push();
		var fwd = velocity.WithZ( 0f );
		if ( fwd.Length < 40f ) fwd = source.WorldRotation.Forward.WithZ( 0f );
		if ( fwd.Length < .01f ) fwd = Vector3.Forward;
		var origin = contact + normal * 4f;
		var burst = Sandbox.GameObject.Clone( "effects/st_arsenal.prefab", new Transform( origin, Rotation.LookAt( fwd.Normal ) ), null, false, "ST / " + ((StBomb)index).ToString() );
		if ( !burst.IsValid() ) return false;
		var field = burst.GetComponent<SatelliteBombField>( true );
		if ( !field.IsValid() ) { burst.Destroy(); return false; }
		burst.Flags |= GameObjectFlags.NotSaved;
		field.Variant = index;
		field.StartedAt = Time.Now;
		field.Surface = normal;
		if ( field.Kind == StBomb.Napalm ) burst.Components.Create<SatelliteNapalm>();
		
		burst.Enabled = true;
		burst.NetworkSpawn( true, null );
		field.Prepare();
		field.Impact( target, contact, source );
		source.Destroy();
		return true;
	}

	// A fixed gun or a parked hull may be the first static collider on the ray
	// to its own centre. Exclude only the intended target, never other cover.
	internal bool Clear( Vector3 from, Vector3 to, GameObject target = null )
	{
		var ray = Scene.Trace.Ray( from, to ).IgnoreDynamic().WithoutTags( "satellite_fx", "trigger", "player", "npc", "water" );
		if ( target.IsValid() ) ray=ray.IgnoreGameObjectHierarchy(target);
		var hit=ray.Run();
		return !hit.StartedSolid && !hit.Hit;
	}

	private void Prepare()
	{
		if ( _built ) return;
		_built = true;
		var up = Vector3.Up;
		var point = WorldPosition;
		if ( Kind == StBomb.Flare || Kind == StBomb.Storm )
		{
			float rise = Kind == StBomb.Flare ? 390f*ReachScale : 910f*ReachScale;
			var ceiling = Scene.Trace.Ray( point, point + up * (rise+204f) ).IgnoreDynamic().WithoutTags( "trigger", "satellite_fx" ).Run();
			float room=ceiling.Hit ? MathX.Clamp( (ceiling.EndPosition-point).z-14f,0f,rise+190f ) : rise+190f;
			CanopyScale=MathX.Clamp((room-98f)/482f,0f,1f);
			FlareTop = point + up * MathX.Clamp( room-(Kind==StBomb.Flare?190f*CanopyScale:0f),0f,rise );
		}
		if ( Kind==StBomb.Shard ) { Scatter(); return; }
		if ( Kind != StBomb.Cluster && Kind != StBomb.Storm ) return;
		var cluster = Kind == StBomb.Cluster;
		int desired = cluster ? 8 : 5;
		var pivot = point + up * 4f;
		for ( int i = 0; i < desired; i++ )
		{
			var radial = WorldRotation * Rotation.FromYaw( i * 137.51f + 36f ).Forward;
			var offset = radial * (Range * (.22f + .64f * (i + 1f) / desired));
			var end = pivot + offset;
			var wall = Scene.Trace.Ray( pivot, end ).IgnoreDynamic().WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( wall.StartedSolid ) continue;
			if ( wall.Hit ) end = wall.EndPosition - radial * 12f;
			if ( (end - pivot).Length < 32f ) continue;
			var fall = Scene.Trace.Ray( end, end - up * 320f ).IgnoreDynamic().WithoutTags( "trigger", "satellite_fx", "sky" ).Run();
			if ( !fall.Hit || fall.StartedSolid || fall.Normal.z < .46f ) continue;
			var site = fall.EndPosition + up * 4f;
			if ( !Clear(pivot,site) ) continue;
			bool duplicate=false;
			for ( int j=0; j<Count; ++j ) if ( (Sites[j]-site).LengthSquared<92f*92f ) duplicate=true;
			if ( duplicate ) continue;
			if ( cluster )
			{
				float arc=335f*ReachScale;
				for ( int j=1; j<=3; ++j )
				{
					float q=j*.25f;
					var floor=point+(site-point)*q;
					var roof=Scene.Trace.Ray(floor,floor+up*(arc+34f)).IgnoreDynamic().WithoutTags("trigger","satellite_fx").Run();
					if ( roof.StartedSolid ) arc=0f;
					else if ( roof.Hit ) arc=MathX.Clamp(roof.Distance-14f,0f,arc);
				}
				ClusterRise[Count]=arc;
			}
			Sites[Count++] = site;
		}
		if ( Count == 0 ) Sites[Count++] = point;
		// In tight spaces there are fewer real targets. Never show a strike without its impact.
		if ( !cluster )
			for ( int i=0; i<Count; ++i )
			{
				var start = FlareTop + (Sites[i]-point).WithZ(0f)*.53f;
				var hit = Scene.Trace.Ray( Sites[i], start ).IgnoreDynamic().WithoutTags( "trigger", "satellite_fx" ).Run();
				Leaders[i] = hit.Hit ? hit.EndPosition : start;
			}
	}

	internal float Delay( int i ) => Kind == StBomb.Cluster ? .24f + i * .155f :
		i switch { 0 => .57f, 1 => 1.1f, 2 => 1.36f, 3 => 2.38f, _ => 3.31f };

	private void Hit( Vector3 p, float radius, float power, float force, GameObject ignore = null )
	{
		var hit = new DamageInfo( power, GameObject, GameObject ) { Origin = p, Position = p };
		hit.Tags.Add( Kind==StBomb.Flash ? "st_flash" : "explosion" );
		if ( Kind != StBomb.Flash && Kind != StBomb.Wave && Kind != StBomb.Shard ) hit.Tags.Add( "st_air_splash" );
		RadiusDamage.ApplyDamage( new Sphere( p, radius ), hit, force, ignore ?? GameObject, true );
	}

	private void Impact( GameObject target, Vector3 contact, GameObject source )
	{
		// The spent case still occupies the contact point this tick. Exclude its
		// collider from splash sight lines before it is destroyed by Release.
		var shell = source.GetComponent<BoxCollider>();
		if ( shell.IsValid() ) shell.Enabled = false;
		var p = WorldPosition;
		switch ( Kind )
		{
			case StBomb.Flash: Hit( p, 115f*ReachScale, 9f, .08f, source ); break;
			// Wave, frost and quake apply their effects as each front arrives.
			case StBomb.Shard:
				Hit( p, 390f*ReachScale, 195f, .38f, source );
				// The outer pulse arrives later, alongside individual traced fragments.
				break;
			case StBomb.Blast:
				var hull = SatelliteStrikeSystem.MountVehicleHit( target, contact, p, source, source, 3, "st_bomb_direct" );
				Hit( p, Range, 860f, 1.42f, hull ?? source );
				break;
			case StBomb.Emp: Interfere(WorldPosition,Range,.42f); _next = .25f; break;
			// Cover the center even if the secondary bursts all land outside it.
			case StBomb.Cluster: Hit( p, Range * .58f, 325f, .42f, source ); break;
			case StBomb.Storm: Hit( p, Range * .52f, 250f, .35f, source ); break;
			case StBomb.Napalm: Hit( p, Range, 325f, .44f, source ); break;
			
		}
	}

	internal bool Inside( Vector3 p )
	{
		return (p - WorldPosition).LengthSquared <= Range * Range && Clear( WorldPosition, p );
	}

	internal readonly Vector3[] Conductors = new Vector3[6];
	internal int Conducting;
	private bool Link( Vector3 origin, float radius, Vector3 point, GameObject target )
	{
		if ( (point-origin).LengthSquared>=radius*radius || !Clear(origin,point,target) ) return false;
		for(int i=0;i<Conducting;i++)
			if((Conductors[i]-point).LengthSquared<2500f)return true;
		if(Conducting<Conductors.Length)Conductors[Conducting++]=point;
		return true;
	}

	private void Interfere( Vector3 origin, float radius, float duration )
	{
		Conducting=0;
		float until = StartedAt + Life;
		if ( until > Time.Now + duration ) until = Time.Now + duration;
		foreach ( var gun in Scene.GetAllComponents<SatelliteGroundWeapon>() )
			if ( gun.Active && Link( origin, radius, gun.WorldPosition + Vector3.Up * 16f, gun.GameObject ) && gun.JammedUntil < until ) gun.JammedUntil = until;
		foreach ( var gun in Scene.GetAllComponents<SatelliteCrewGun>() )
			if ( gun.Active && Link( origin, radius, gun.WorldPosition, gun.GameObject ) && gun.JammedUntil < until ) gun.JammedUntil = until;
		foreach ( var gun in Scene.GetAllComponents<AircraftAbilitySystem>() )
			if ( gun.Active && Link( origin, radius, gun.WorldPosition, gun.GameObject ) && gun.JammedUntil < until ) gun.JammedUntil = until;
		foreach ( var gun in Scene.GetAllComponents<SatelliteAircraft>() )
			if ( gun.Active && Link( origin, radius, gun.WorldPosition, gun.GameObject ) && gun.JammedUntil < until ) gun.JammedUntil = until;
		foreach ( var relay in Scene.GetAllComponents<SatelliteDroneStation>() )
			if ( relay.Active && Link( origin, radius, relay.WorldPosition + Vector3.Up * 8f, relay.GameObject ) && relay.JammedUntil < until ) relay.JammedUntil = until;
	}

		// Shared, bounded trajectories. Hit detection runs even with the VFX budget exhausted.
	internal const int FragmentCount = 26;
	internal readonly Vector3[] ShardEnd = new Vector3[FragmentCount];
	internal readonly float[] ShardSpan = new float[FragmentCount];
	internal readonly float[] ShardStop = new float[FragmentCount];
	private readonly float[] _arch = new float[FragmentCount];
	private float _previousAge;
	private void Scatter()
	{
		float seed=(WorldPosition.x*.124f+WorldPosition.y*.315f+StartedAt*.79f)%361f;
		for ( int i=0; i<FragmentCount; ++i )
		{
			var ray=Rotation.FromYaw(seed+137.5f*i).Forward;
			float h=((i*43+37)%101)/101f;
			float f=.25f+.75f*((i*17+3)%FragmentCount)/(FragmentCount-1f);
			var end=WorldPosition+ray*(Range*f);
			var fall=Scene.Trace.Ray(end+Vector3.Up*24f,end-Vector3.Up*180f)
				.IgnoreDynamic().WithoutTags("satellite_fx","trigger","player","sky").Run();
			ShardEnd[i]=fall.Hit && !fall.StartedSolid ? fall.EndPosition+Vector3.Up*2f : end;
			_arch[i]=(83f+507f*h*h)*ReachScale;
			ShardSpan[i]=.09f+.43f*f+.19f*h;
			ShardStop[i]=1f;
		}
	}
	internal Vector3 FragmentPoint( int i, float t )
	{
		return WorldPosition+(ShardEnd[i]-WorldPosition)*t+Vector3.Up*(_arch[i]*t*(1f-t));
	}

	private void TraceFragments( float age )
	{
		for ( int i=0; i<FragmentCount; ++i )
		{
			float span=ShardSpan[i];
			if ( span<=0f || ShardStop[i]<1f || _previousAge>=span ) continue;
			float t=_previousAge/span;
			float end=Unit(age/span);
			while ( t<end )
			{
				float next=t+.16f<end ? t+.16f : end;
				var a=FragmentPoint(i,t);
				var b=FragmentPoint(i,next);
				var hit=Scene.Trace.Ray(a,b).WithoutTags("satellite_fx","trigger","sky","water").Run();
				if ( hit.Hit || hit.StartedSolid )
				{
					float part=hit.StartedSolid ? 0f : Unit((hit.EndPosition-a).Length/((b-a).Length+.001f));
					ShardStop[i]=t+(next-t)*part;
					if ( hit.GameObject.IsValid() )
					{
						var receiver=hit.GameObject.GetComponentInParent<Component.IDamageable>();
						if ( receiver is Component c && c.IsValid() && _second.Add(c.GameObject) )
							ContactDamage(receiver,hit.EndPosition,42f*(1f-.54f*ShardStop[i]));
					}
					break;
				}
				t=next;
			}
		}
		_previousAge=age;
	}

	internal const float CollapseAt = 5.35f;
	// Only the pull reaches the outer skirt. The discharge still uses the original Range.
	internal float FieldRadius => Kind==StBomb.Vortex ? Range*1.7f : Range;
	internal const float PulseInterval = .52f;
	internal const float QuakeTransit = 1.78f;
	internal const float WaveTransit = .79f;
	private readonly HashSet<GameObject> _first = new();
	private readonly HashSet<GameObject> _second = new();
	private readonly HashSet<GameObject> _third = new();
	private readonly List<SatelliteBombField> _others = new();
	private readonly Dictionary<Rigidbody,float> _lanes = new();
	private int _beforeSelf;

	private static float Unit( float x ) => MathX.Clamp( x, 0f, 1f );
	private static float Smooth( float x )
	{
		float a=Unit(x);
		return a*a*(3f-2f*a);
	}

	// Rigidbody.MassCenter already includes model scale. Its coordinates are local to the body.
	internal static Vector3 Center( Rigidbody body ) => body.WorldPosition + body.WorldRotation * body.MassCenter;
	internal static bool Vehicle( Rigidbody body )
	{
		var tags=body.GameObject.Root.Tags;
		return tags.Has("vehicle") || tags.Has("st_armor") || tags.Has("satellite_aircraft") ||
			body.GetComponent<AircraftController>().IsValid() || body.GetComponent<SatelliteAircraft>().IsValid();
	}

	internal float FreezeAt( float distance ) => .06f + .78f * distance / Range;
	internal float ThawAt( float distance ) => 6.7f - 2.8f * distance / Range;
	internal float Ice( float d, float age )
	{
		if ( d >= Range ) return 0f;
		return Smooth((age-FreezeAt(d))/.27f) * Smooth((ThawAt(d)-age)/.79f);
	}

	// A target feels the strongest overlapping field. Ice holds objects until the shell
	// thins. One physical update per target keeps two nearby fields from fighting.
	private float Influence( float d, float t )
	{
		if ( d>=FieldRadius || t<=0f ) return 0f;
		if ( Kind==StBomb.Frost ) return 2f*Ice(d,t);
		if ( t>=CollapseAt ) return 0f;
		float depth=1f-d/FieldRadius;
		float onset=Smooth((t-.18f*(1f-depth))/.68f);
		return onset*Smooth(depth/.10f)*(.10f+.90f*depth*depth);
	}

	private bool Leads( Vector3 point, float influence, GameObject target )
	{
		for ( int i=0; i<_others.Count; ++i )
		{
			var other=_others[i];
			if ( !other.IsValid() ) continue;
			float score=other.Influence((point-other.WorldPosition).Length,other.Age);
			if ( score < influence ) continue;
			if ( score == influence && (other.StartedAt<StartedAt || (other.StartedAt==StartedAt && i>=_beforeSelf)) ) continue;
			if ( other.Clear(other.WorldPosition,point,target) ) return false;
		}
		return true;
	}

	private static float Mobility( Rigidbody body, bool vehicle )
	{
		if ( vehicle ) return .29f;
		// Lightweight debris is easily lifted. A heavy prop slides before it lifts.
		return .19f + .81f / (1f + MathX.Clamp(body.Mass-24f,0f,10000f)/215f);
	}

	private void Pull( Rigidbody body, PlayerController ctrl, Vector3 delta, float age, float strength, float dt )
	{
		bool person=ctrl.IsValid();
		bool vehicle=!person && Vehicle(body);
		float mobility=person ? .79f : Mobility(body,vehicle);
		float close=Smooth(1f-(CollapseAt-age)/.91f);
		float grip=Smooth(strength/.47f);
		float lift=grip*(1f-close);
		float height=person ? 121f : vehicle ? 70f : 222f;
		var flat=delta.WithZ(0f);
		float radius=flat.Length;
		var outward=radius>.1f ? flat.Normal : Vector3.Zero;
		var tangent=Vector3.Cross(Vector3.Up,outward);
		float spin=Smooth(strength/.66f)*(1f-close);
		// Choose a stable orbit from the approach vector, then let the debris precess.
		float lane=0f;
		if ( !person && !vehicle )
		{
			if ( !_lanes.TryGetValue(body,out float phase) )
			{
				phase=outward.x*289f+outward.y*147f+radius*.31f;
				_lanes[body]=phase;
			}
			lane=Rotation.FromYaw(phase+age*93f).Forward.x;
			height+=lane*102f;
		}
		float orbit=(person?88f:vehicle?35f:178f+lane*62f)*spin*mobility;
		// Speed and available acceleration grow together. Brake only at the inner orbit.
		float inward=MathX.Clamp((radius-orbit)*7.5f,-190f,(person?1470f:2000f)*strength);
		float sideways=spin*Smooth(radius/153f)*(person?317f:vehicle?211f:532f-lane*111f);
		float up=MathX.Clamp((42f+height*lift-delta.z)*5.1f,-590f,553f);
		var desired=(-outward*inward+tangent*sideways+Vector3.Up*up)*mobility;
		// Slide loose props along the ground without arresting lateral motion at the edge.
		var change=(desired-body.Velocity)*grip;
		float deficit=inward*mobility+Vector3.Dot(body.Velocity,outward);
		// Let heavy objects break ground friction without increasing their cruising speed.
		float traction=(1f-mobility)*(1f-grip);
		if ( deficit>0f ) change-=outward*(deficit*(1f-grip+traction));
		change*=(person ? 10f : 8.6f)*Smooth(strength/.11f);
		if ( body.Gravity ) change-=Scene.PhysicsWorld.Gravity*(body.GravityScale*mobility*strength*(.49f+.51f*lift));
		float limit=(person?4320f:6100f)*(mobility+.54f*traction)*strength;
		if ( change.LengthSquared>limit*limit ) change=change.Normal*limit;
		if ( person && strength>.17f ) ctrl.PreventGrounding(.085f);
		body.Velocity+=change*dt;
		if ( !person && !vehicle )
		{
			var angular=body.AngularVelocity;
			var want=Vector3.Up*(spin*(2.3f+lane))+tangent*(lift*(1.9f+lane*1.6f));
			body.AngularVelocity+=(want-angular)*Unit(dt*4.85f*mobility*strength);
		}
	}

	// Native explosion damage also applies its own instant player knockback. The
	// moving fronts use their own impulse and deal damage only at contact.
	private void ContactDamage( Component.IDamageable receiver, Vector3 point, float damage )
	{
		if ( receiver is null || damage<=0f ) return;
		var info=new DamageInfo(damage,GameObject,GameObject){ Origin=WorldPosition,Position=point };
		info.Tags.Add(Kind==StBomb.Frost?"st_frost":Kind==StBomb.Quake?"st_seismic":Kind==StBomb.Shard?"st_fragment":"st_wave");
		if ( Kind!=StBomb.Wave && Kind!=StBomb.Shard ) info.Tags.Add("st_air_splash");
		receiver.OnDamage(info);
	}

	private void ApplyField( GameObject obj, Rigidbody body, PlayerController ctrl, Component.IDamageable receiver, Vector3 point, float age, float dt )
	{
		var delta=point-WorldPosition;
		float d=delta.Length;
		if ( d>=FieldRadius ) return;
		bool person=ctrl.IsValid();
		bool mobile=body.IsValid() && body.MotionEnabled;
		if ( Kind==StBomb.Frost || Kind==StBomb.Vortex )
		{
			float score=Influence(d,age);
			if ( score<=0f || !Clear(WorldPosition,point,obj) || !Leads(point,score,obj) ) return;
			if ( Kind==StBomb.Vortex )
			{
				if ( mobile ) Pull(body,ctrl,delta,age,score,dt);
				return;
			}
			float ice=score*.5f;
			if ( mobile )
			{
				float grip=Unit(ice*dt*44f);
				var v=body.Velocity;
				if ( person ) ctrl.WishVelocity*=1f-ice;
				// Airborne objects may land. Never pin a falling player to empty air.
				float fall=v.z<0f ? v.z : v.z*(1f-grip);
				body.Velocity=new Vector3(v.x*(1f-grip),v.y*(1f-grip),fall);
				if(!person)body.AngularVelocity*=1f-grip;
			}
			if ( ice>.1f && _first.Add(obj) ) ContactDamage(receiver,point,56f*(1f-d/Range));
			return;
		}

		if ( Kind==StBomb.Shard )
		{
			if ( receiver is null || age<.09f+.43f*d/Range || !_first.Add(obj) || !Clear(WorldPosition,point,obj) ) return;
			ContactDamage(receiver,point,198f*(1f-d/Range));
			return;
		}
		bool quake=Kind==StBomb.Quake;
		if ( quake && (delta.z>211f || delta.z < -134f) ) return;
		if ( quake && person && !ctrl.IsOnGround && delta.z>89f ) return;
		for(int i=0;i<(quake?3:1);i++)
		{
			float fraction=quake ? .54f+.23f*i : 1f;
			float u=d/Range;
			if ( u>=fraction ) continue;
			var seen=i==0?_first:i==1?_second:_third;
			if ( seen.Contains(obj) ) continue;
			float time=age-i*PulseInterval;
			float q=Unit(time/WaveTransit);
			float front=quake ? time/QuakeTransit : q*(2f-q);
			if ( u>front || time<0f ) continue;
			// A body entering the empty wake after a wave has passed is not a new impact.
			float last=time-dt-.051f;
			float back=Unit(last/WaveTransit);
			float wake=quake ? last/QuakeTransit : back*(2f-back);
			if ( last>0f && u<wake-.06f ) { seen.Add(obj); continue; }
			seen.Add(obj);
			if ( !Clear(WorldPosition,point,obj) ) continue;
			float weight=1f-u/fraction;
			if ( mobile )
			{
				bool vehicle=!person && Vehicle(body);
				float factor=person?1f:Mobility(body,vehicle);
				var radial=delta.WithZ(0f).Normal;
				var side=Vector3.Cross(Vector3.Up,radial);
				var impulse=quake
					? (Vector3.Up*(person?209f:613f)+radial*142f+side*(i==1?-238f:158f))*(1f-i*.12f)
					: radial*(person?829f:1190f)+Vector3.Up*(person?368f:551f);
				if(person)ctrl.PreventGrounding(.14f);
				body.Velocity+=impulse*(weight*factor);
				if(!person && !vehicle)body.AngularVelocity+=side*(weight*factor*(quake?4.3f:8.7f));
			}
			float power=quake ? (i==0?385f:224f) : 145f;
			ContactDamage(receiver,point,power*weight);
			if(!obj.IsValid())return;
		}
	}

	private float _lastScan = -.1f;
	private void TickField( float age, bool final = false )
	{
		_others.Clear();
		if ( Kind==StBomb.Frost || Kind==StBomb.Vortex )
		{
			foreach ( var field in Scene.GetAllComponents<SatelliteBombField>() )
			{
				if ( field==this ) { _beforeSelf=_others.Count; continue; }
				if ( !field.Active ) continue;
				if ( field.Kind==StBomb.Vortex && field.Age>=CollapseAt ) continue;
				if ( field.Kind!=StBomb.Frost && field.Kind!=StBomb.Vortex ) continue;
				if ( (field.WorldPosition-WorldPosition).Length<FieldRadius+field.FieldRadius ) _others.Add(field);
			}
		}

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( !player.Active || player.Health<=0f || player.IsSpawnProtected || !player.Controller.IsValid() ) continue;
			var ctrl=player.Controller;
			var body=ctrl.Body;
			if ( !body.IsValid() || !body.MotionEnabled || body.Tags.Has("noclip") || player.GetComponentInParent<BaseChair>().IsValid() ) continue;
			ApplyField(player.GameObject,body,ctrl,player,player.WorldPosition+Vector3.Up*32f,age,Time.Delta);
		}

		if ( !final && age-_lastScan<.028f ) return;
		float dt=MathX.Clamp(age-_lastScan,.001f,.063f);
		_lastScan=age;
		float radius=FieldRadius;
		float limit=radius+512f;
		foreach ( var body in Scene.Get<SatelliteMapSystem>().Cache.Near( WorldPosition, limit ) )
		{
			if ( !body.IsValid() || !body.Active || body.IsProxy || (body.WorldPosition-WorldPosition).LengthSquared>limit*limit ) continue;
			if ( body.Tags.Has("satellite_fx") || body.Tags.Has("trigger") || body.GetComponentInParent<Player>().IsValid() ) continue;
			var point=Center(body);
			if ( (point-WorldPosition).LengthSquared>=radius*radius ) continue;
			var receiver=body.GetComponent<Component.IDamageable>();
			if ( !body.MotionEnabled && (Kind==StBomb.Vortex || receiver is null) ) continue;
			ApplyField(body.GameObject,body,null,receiver,point,age,dt);
		}
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( !npc.Active || npc.Health<=0f || npc.GetComponent<Rigidbody>().IsValid() ) continue;
			if ( npc is Component.IDamageable target ) ApplyField(npc.GameObject,null,null,target,npc.WorldPosition+Vector3.Up*27f,age,dt);
		}
	}

	private void ReleaseBodies( float radius, float power )
	{
		foreach ( var body in Scene.Get<SatelliteMapSystem>().Cache.Bodies )
		{
			if ( !body.IsValid() || !body.Active || !body.MotionEnabled || body.IsProxy || body.Tags.Has("satellite_fx") || body.Tags.Has("trigger") ) continue;
			var point=Center(body);
			var delta=point-WorldPosition;
			float d=delta.Length;
			if ( d>=radius || body.GetComponentInParent<Player>().IsValid() || !Clear(WorldPosition,point,body.GameObject) ) continue;
			var flat=delta.WithZ(0f);
			var dir=flat.Length>.1f ? flat.Normal : body.WorldRotation.Forward.WithZ(0f).Normal;
			bool vehicle=Vehicle(body);
			float impulse=Mobility(body,vehicle)*power*(1f-d/radius);
			float keep=Kind==StBomb.Vortex ? 1f-Unit(impulse*.83f) : 1f;
			body.Velocity=body.Velocity*keep+(dir*890f+Vector3.Up*535f)*impulse;
			if ( !vehicle ) body.AngularVelocity+=Vector3.Cross(dir,Vector3.Up)*(impulse*7.2f);
		}
	}

	protected override void OnStart()
	{
		Prepare();
		var node = new GameObject( GameObject, false, "Impact layers" );
		node.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		node.Tags.Add( "satellite_fx" );
		node.LocalPosition = Vector3.Zero;
		_display = node.Components.Create<SatelliteBombDisplay>();
		_display.Field = this;
		node.Enabled = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var age=Age;
		if ( age>=Life ) { GameObject.Destroy(); return; }
		if ( age<_next ) return;
		switch ( Kind )
		{
			case StBomb.Shard:
				if ( _step!=0 ) break;
				TraceFragments(age);
				TickField(age,age>=.72f);
				if ( age>=.72f ) _step=1;
				break;
			case StBomb.Wave:
			case StBomb.Quake:
				if ( _step!=0 ) break;
				float end=Kind==StBomb.Wave ? WaveTransit : QuakeTransit+2f*PulseInterval;
				TickField(age,age>=end);
				if ( age>=end ) _step=1;
				break;
			case StBomb.Emp: Interfere(WorldPosition,Range,.42f); _next=age+.25f; break;
			case StBomb.Vortex:
				if ( age<CollapseAt ) TickField(age);
				else if ( _step==0 )
				{
					_step=1;
					Hit(WorldPosition,Range*.81f,720f,0f);
					ReleaseBodies(Range*.81f,1.08f);
				}
				break;
			case StBomb.Cluster:
			case StBomb.Storm:
				while ( _step<Count && age>=Delay(_step) )
				{
					bool small=Kind==StBomb.Cluster;
					var site=Sites[_step++];
					Hit(site,SiteRadius,small?328f:456f,small?.43f:.65f);
					if ( !small ) Interfere(site,SiteRadius,1.35f);
				}
				break;
			case StBomb.Pressure:
				if ( _step==0 && age>=.46f )
				{
					_step=1;
					Hit(WorldPosition,Range,1250f,0f);
					ReleaseBodies(Range,1.36f);
				}
				break;
			case StBomb.Frost:
				if ( age<6.7f ) TickField(age);
				break;
		}
	}
}
