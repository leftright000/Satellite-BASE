using Sandbox;
using Sandbox.Rendering;
using System.Collections.Generic;

// Local, age-driven render layers. Gameplay never reads particle counts or the camera.
public sealed class SatelliteBombDisplay : Component
{
	internal SatelliteBombField Field;
	private StBomb Kind => Field.Kind;
	private Vector3 P => Field.WorldPosition;
	private Vector3 U => Vector3.Up;
	private float _age, _next, _recheck;
	private int _requested, _allowed, _left, _lines;
	private bool _shake;
	private SatelliteNapalm _fire;
	private PointLight _light;
	private readonly LineRenderer[] _paths = new LineRenderer[12];
	private readonly Layer[] _layers = new Layer[7];
	// Resolve the version inside the method so a live Breen reload also switches atlases.
	private string TextureKey( int slot ) => slot switch {
		0=>"billow", 1=>"ember", 2=>"mist", 3=>"glow", 4=>"splinter", 5=>"ash", _=>"plumes4" };
	private static readonly Color Amber = new Color( 3.8f, 1.16f, .18f );
	private static readonly Color Blue = new Color( .23f, 1.72f, 3.4f );
	private static readonly Color Violet = new Color( 1.72f, .39f, 3f );
	private static readonly Color Soot = new Color( .128f, .107f, .096f );
	private static readonly Color Dust = new Color( .56f, .43f, .31f );
	private static readonly Color Ice = new Color( .47f, .86f, 1f );
	private CameraComponent _eye;
	private CommandList _commands;
	private Material _filter;

	private sealed class Layer
	{
		internal ParticleEffect Fx;
		internal int Used, Previous;
		internal readonly List<Particle> Pool = new();
	}
	private ModelRenderer _contact;
	private ModelRenderer _cloud;
	private bool _cloudActive;
	private readonly ModelRenderer[] _debris = new ModelRenderer[10];
	private int _seed;
	private bool _atlasFailed, _showContact, _showLight;
	private int _visibleDebris;
	private Vector3 Normal => Field.Surface.LengthSquared>.25f ? Field.Surface.Normal : U;

	// One footprint for the strip. Only refresh on ignition or when frost changes the
	// patch set. Red is fuel, green and blue encode ground height and extinction time.
	private Texture _fuelMap;
	private int _quenchedVersion = -1;
	private bool BindFuel()
	{
		if ( !_fire.IsValid() || _fire.PatchCount==0 ) return false;
		if ( _fuelMap.IsValid() && !_fuelMap.IsError && _quenchedVersion==_fire.Quenched ) return true;
		var surface=new Bitmap(192,96,false);
		surface.Clear(Color.Black);
		surface.SetAntialias(true);
		var inv=Field.WorldRotation.Inverse;
		for ( int i=0; i<_fire.PatchCount; i++ )
		{
			if ( _fire.Extinguished(i) ) continue;
			var local=inv*(_fire.Patch(i)-P);
			float radius=_fire.Size(i)/SatelliteNapalm.Scale;
			float weight=radius/84f;
			surface.SetFill(new Color(weight,weight*Sat(.5f+local.z/320f),weight*Sat(_fire.End(i)/16f)));
			float pixels=.075f/SatelliteNapalm.Scale;
			surface.DrawCircle(96f+local.x*pixels,48f+local.y*pixels,radius*.075f);
		}
		surface.Blur(1.05f,true);
		if ( !_fuelMap.IsValid() || _fuelMap.IsError ) _fuelMap=surface.ToTexture(false);
		else _fuelMap.Update(surface);
		surface.Dispose();
		if ( !_fuelMap.IsValid() || _fuelMap.IsError ) return false;
		_cloud.Attributes.Set("NapalmFuel",_fuelMap);
		_quenchedVersion=_fire.Quenched;
		return true;
	}

	// One local depth-clipped medium per field. Never attach one renderer to each patch.
	private bool Volume( int shape, Vector3 basePoint, Vector3 extent, float flow, float growth,
		float heat, float fade, float opacity, Vector3 tint )
	{
		if ( fade <= 0f || extent.z < 1f || _allowed < 6 ) return false;
		int quality = SatelliteVfxSettings.GetQuality();
		if ( !_cloud.IsValid() )
		{
			var box = Model.Load( "models/satellite_support/fx/blast_volume.vmdl" );
			var mat = Material.Load( shape == 3 ? "materials/st_arsenal/fuel_strip.vmat" : "materials/st_arsenal/cloud.vmat" );
			var noise = Texture.Load( "textures/satellite_support/pyro/crown_volume.vtex" );
			if ( !box.IsValid() || box.IsError || !mat.IsValid() || mat.IsError ||
				!noise.IsValid() || noise.IsError || noise.Width != 512 || noise.Height != 512 ) return false;
			_cloud = Node( "Continuous smoke" ).Components.Create<ModelRenderer>();
			_cloud.Model = box;
			_cloud.MaterialOverride = mat;
			SatelliteFxMesh.ConfigureProxy( _cloud );
			_cloud.Attributes.Set( "CloudNoiseLut", noise );
			if ( shape == 3 ) _quenchedVersion = -1;
		}
		if ( shape==3 && !BindFuel() ) return false;
		// Storm is already fitted to the traced ceiling and its actual strike sites.
		// The fire map keeps its measured terrain heights when the strip widens.
		if ( shape==3 )
			extent=new Vector3(extent.x*SatelliteNapalm.Scale,extent.y*SatelliteNapalm.Scale,extent.z);
		else if ( shape!=2 )
		{
			var anchor=Kind==StBomb.Smoke ? Field.SmokeBase : P;
			basePoint=anchor+(basePoint-anchor)*Field.ReachScale;
			extent*=Field.ReachScale;
		}
		var axis = Field.WorldRotation.Forward.WithZ( 0f ).Normal;
		var center = basePoint + U * extent.z;
		_cloud.WorldPosition = center;
		_cloud.WorldRotation = Rotation.LookAt( axis, U );
		_cloud.GameObject.LocalScale = extent * 2f;
		int steps = quality == 0 ? 9 : quality == 1 ? 16 : quality == 2 ? 32 : 46;
		if ( _allowed < 92 || _allowed * 2 < _requested ) steps = steps * 2 / 3;
		_cloud.Attributes.Set( "CloudCenter", center );
		_cloud.Attributes.Set( "CloudAxis", axis );
		_cloud.Attributes.Set( "CloudExtent", extent );
		_cloud.Attributes.Set( "CloudFrame", new Vector3( shape, flow, _seed + 1f ) );
		_cloud.Attributes.Set( "CloudState", new Vector3( Sat(growth), Sat(heat), Sat(fade) ) );
		_cloud.Attributes.Set( "CloudQuality", new Vector3( steps, opacity, steps >= 24 ? 1f : 0f ) );
		_cloud.Attributes.Set( "CloudAlbedo", tint );
		return true;
	}

	private bool Atmosphere( float t )
	{
		float life = Field.Life;
		float age = Sat(t/life);
		var earth = new Vector3(.35f,.254f,.184f);
		switch ( Kind )
		{
			case StBomb.Smoke:
			{
				float k = .052f + .948f*Ease(t/2.63f);
				return Volume(1,Field.SmokeBase-U*(19f*k),new Vector3(673f,526f,223f+73f*age)*k,
					t*.43f,k,0f,Ease(t*7f)*Sat((life-t)/4.3f),8.7f,new Vector3(.688f,.721f,.748f));
			}
			case StBomb.Shard:
			{
				float k=Ease(t*3.48f);
				return Volume(11,P-U*9f,new Vector3(880f,880f,171f+211f*age)*(.16f+.84f*k),t*1.05f,
					k,Sat(1.37f-t*3.9f),Ease(t*16f)*Sat((life-t)*.65f),5.41f,new Vector3(.227f,.19f,.16f));
			}
			case StBomb.Quake:
			{
				return Volume(7,P-U*13f,new Vector3(1960f,1960f,367f),t*.72f,t/3.38f,0f,
					Ease(t*7f)*Sat((life-t)*.54f),2.37f,earth);
			}
			case StBomb.Pressure:
			{
				float ignite=Sat((t-.46f)/5.54f);
				float spread=.03f+.59f*Ease(t/.52f)+.38f*Ease(ignite*5.7f);
				float heat=Sat((t-.46f)*18f)*Sat(1.55f-ignite*4.85f);
				float h=94f*spread+837f*Ease(ignite*4.25f)+397f*ignite;
				return Volume(8,P-U*h*.066f,new Vector3(2330f*spread,2210f*spread,h),
					.65f*t,ignite,heat,Ease(t*6f)*Sat((life-t)*.46f),3.7f+6f*Ease(ignite*19f),new Vector3(.143f,.125f,.112f));
			}
			case StBomb.Blast:
			{
				float u=age,r=645f;
				float k = .05f+.95f*Ease(u*6.7f);
				float h = r*(.92f*k+.71f*Ease(u));
				float w = r*(1.67f*k+.31f*Ease(u));
				var drift = Vector3.Forward*(r*u*u*.52f);
				float heat = Sat(1.14f-u*4.38f);
				return Volume(0,P+drift-U*(h*.107f),new Vector3(w,w,h),2.75f*Ease(u)+.86f*u,
					Ease(u),heat,Ease(24f*u)*Sat((1f-u)*2.34f),8.6f,new Vector3(.153f,.131f,.118f));
			}
			case StBomb.Cluster:
			{
				float k=Ease(t/1.53f);
				return Volume(5,P-U*18f,new Vector3(1590f,1590f,163f+age*394f)*(.18f+.82f*k),
					t*.82f,k,0f,k*Sat((life-t)*.56f)*.47f,3.8f,earth);
			}
			case StBomb.Napalm:
			{
				if ( !_fire.IsValid() || _fire.PatchCount==0 ) return false;
				float extend=Ease(t/1.87f), lift=Ease(t/3.08f);
				float h=290f+352f*lift;
				return Volume(3,P-U*160f,new Vector3(1300f,660f,h),
					t,extend,_fire.Heat,Ease(t*7.7f)*Sat((life-t)*.66f)*Sat(1.44f*_fire.Haze),6.1f,new Vector3(.092f,.085f,.079f));
			}
			case StBomb.Vortex:
			{
				if(t>=SatelliteBombField.CollapseAt)
					return Volume(9,P-U*16f,new Vector3(1280f,1280f,217f),t, Ease((t-SatelliteBombField.CollapseAt)*1.47f),0f,
						Sat((life-t)*.72f),4f,new Vector3(.32f,.24f,.46f));
				float wind=Ease((SatelliteBombField.CollapseAt-t)*2.35f)*Ease(t*2.9f);
				return Volume(6,P-U*8f,new Vector3(1280f,1280f,326f)*wind,t,age,0f,
					Sat(3f*wind),4.72f,new Vector3(.185f,.13f,.238f));
			}
			case StBomb.Wave:
				return Volume(9,P-U*15f,new Vector3(1000f,1000f,134f),t*2f,Ease(t/SatelliteBombField.WaveTransit),0f,
					Ease(t*13f)*Sat((1.68f-t)*1.31f),5.26f,earth);
			case StBomb.Frost:
				return Volume(10,P-U*14f,new Vector3(1790f,1790f,167f),t*.88f,Sat((t-.06f)/.78f),0f,
					Ease(t*9f)*Sat((4.37f-t)*.37f),4.1f,new Vector3(.36f,.59f,.78f));
			case StBomb.Emp:
			{
				float u=t/1.64f;
				float k=Ease(u*2.15f);
				return Volume(5,P-U*14f,new Vector3(781,781,133)*k,u*2.58f,k,0f,
					Ease(u*8f)*Sat((1f-u)*1.58f)*.52f,3.7f,new Vector3(.13f,.24f,.367f));
			}
		}
		return false;
	}

	// The separate Pyro sheet supplies hot gas, thin wisps and a missing-resource fallback.
	private void Plume( int seq, Vector3 pos, float w, float h, Color color, float a, float angle, float phase )
	{
		// Avoid drawing shaded particle edges across a continuous medium.
		if (_cloudActive && seq!=1 && seq!=5)
			a *= Kind==StBomb.Cluster ? .26f : Kind==StBomb.Storm ? .46f : Kind==StBomb.Vortex ? .33f : .165f;
		if(_left<=0 || a<.006f || w<.2f || h<.2f)return;
		if(_layers[6] is null && !_atlasFailed) _atlasFailed=Open(6) is null;
		if(_atlasFailed)
		{
			Dot(seq==1||seq==5?1:seq==2?5:0,pos,w,h,color,a,angle);
			return;
		}
		Dot(6,pos,w,h,color,a,angle,seq,phase);
	}

	// Project into scene depth. No floating decal quads on sloping terrain.
	private void Contact( float t )
	{
		bool signature=Kind==StBomb.Quake || Kind==StBomb.Frost || Kind==StBomb.Emp;
		if(_allowed<12 || !signature && (_allowed<44 || SatelliteVfxSettings.GetQuality()==0) || Kind==StBomb.Flare || Kind==StBomb.Flash)return;
		float r=Field.Range;
		bool cold=Kind==StBomb.Frost || Kind==StBomb.Emp || Kind==StBomb.Storm || Kind==StBomb.Vortex;
		bool fuel=Kind==StBomb.Napalm;
		float reach=Kind switch { StBomb.Smoke=>659f*Field.ReachScale, StBomb.Vortex=>1290f*Field.ReachScale,
			StBomb.Cluster or StBomb.Storm=>r*.86f+Field.SiteRadius, StBomb.Napalm=>1290f*SatelliteNapalm.Scale, _=>r*1.22f };
		if(!_contact.IsValid())
		{
			var box=Model.Load("models/satellite_support/fx/blast_volume.vmdl");
			var mat=Material.Load("materials/st_arsenal/contact.vmat");
			if(!box.IsValid() || box.IsError || !mat.IsValid() || mat.IsError)return;
			_contact=Node("Ground heat and falloff").Components.Create<ModelRenderer>();
			_contact.Model=box;
			_contact.MaterialOverride=mat;
			SatelliteFxMesh.ConfigureProxy(_contact);
			var axis=Vector3.Cross(Normal,Abs(Normal.z)>.85f?Vector3.Right:U).Normal;
			_contact.WorldRotation=Rotation.LookAt(axis,Normal);
			var travel=Field.WorldRotation.Forward;
			_contact.Attributes.Set("BurnAxis",new Vector3(Vector3.Dot(axis,travel),Vector3.Dot(Vector3.Cross(Normal,axis),travel),0f));
			_contact.GameObject.LocalScale=new Vector3(2.07f,2.07f,.42f)*reach;
			_contact.Attributes.Set("BlastBase",P);
			_contact.Attributes.Set("BlastNormal",Normal);
			_contact.Attributes.Set("BlastScale",reach);
			_contact.Attributes.Set("BlastTint",cold?new Vector3(.18f,.59f,1f):new Vector3(1f,.26f,.038f));
		}
		float u=Kind==StBomb.Pressure?t-.46f:t;
		float fade=Sat((Field.Life-t)/1.55f);
		float burn=Kind==StBomb.Smoke || cold?0f:Kind==StBomb.Wave || Kind==StBomb.Quake?.14f:Kind==StBomb.Cluster || fuel?.083f:.38f;
		float heat=burn*Sat(1f-u/.72f);
		if(cold)heat=.46f*Sat(1f-t*.96f);
		if(fuel && _fire.IsValid())heat=(heat+.33f+.07f*Osc(t*473f))*_fire.Heat;
		if(Kind==StBomb.Storm)heat=0;
		float pulse=Sat(u/1.12f);
		_showContact=true;
		_contact.Attributes.Set("SurfaceEvent",new Vector3(Field.Variant,t,fade));
		_contact.Attributes.Set("BlastPhase",new Vector3(fade*Ease(u*6f),Ease(pulse)*.81f,Sat(1f-pulse*1.2f)*Sat(9f*u)));
		_contact.Attributes.Set("BlastLevel",new Vector3(u<0f?0f:heat*fade,burn,.32f));
	}

	// Bounded client-side rubble. One skipped bounce, then settle and disappear.
	private void Rubble( float t, float scale )
	{
		if(_allowed<92 || t<=0f || t>=2.24f || SatelliteVfxSettings.GetQuality()<1)return;
		int count=_allowed>=195?10:5;
		var n=Normal;
		for(int j=0;j<count;j++)
		{
			int k=j+_seed;
			float h=Hash(k*4+33), b=Hash(k*23+1);
			float span=.42f+h*.88f;
			float q=t/span;
			if(q>=1.56f)continue;
			var bit=_debris[j];
			if(!bit.IsValid())
			{
				var model=Model.Load("models/satellite_support/fx/impact_rubble.vmdl");
				if(!model.IsValid() || model.IsError)return;
				bit=Node("Tumbling debris").Components.Create<ModelRenderer>();
				bit.Model=model;
				bit.Tint=new Color(.093f+.21f*b,.072f+.167f*b,.058f+.149f*b);
				_debris[j]=bit;
			}
			var v=Dir(j*137.5f+_seed);
			var along=v-n*Vector3.Dot(v,n);
			float fall=q<1f?q*(1f-q):.82f*(q-1f)*Sat(1.34f-q);
			float lift=scale*fall*(1.2f+h*1.96f);
			float d=scale*(.48f+b*.51f)*(q<1f?Ease(q*.81f):.9639f+(q-1f)*.38f);
			float size=(.527f+b)*scale*.031f*Sat((1.56f-q)*5f);
			_visibleDebris |= 1<<j;
			bit.WorldPosition=P+n*(lift+.38f*size)+along*d;
			bit.WorldRotation=new Angles(137f*k+q*582f,k*39f+q*297f,q*469f).ToRotation();
			bit.LocalScale=new Vector3(size,size*.74f,size*(.58f+h));
		}
	}

	private float Abs( float v ) => v<0f ? -v : v;
	private float Sat( float t ) => MathX.Clamp( t, 0f, 1f );
	private float Ease( float t ) { t = Sat( t ); return t * (2f-t); }
	private float Hash( int i ) => Scramble( (i*733+317+Field.Variant*29)%997 );
	private float Scramble( int x ) => ((x*x*337+x*181+87)%1009)/1009f;
	private Vector3 Dir( float angle ) => Rotation.FromYaw( angle ).Forward;
	private float Osc( float angle ) => Rotation.FromYaw( angle ).Forward.y;
	private GameObject Node( string name )
	{
		var n = new GameObject( GameObject, true, name );
		n.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		n.Tags.Add( "satellite_fx" );
		n.LocalPosition = Vector3.Zero;
		return n;
	}

	protected override void OnStart()
	{
		if ( !Field.IsValid() ) return;
		_fire = Field.GetComponent<SatelliteNapalm>();
		_seed = (int)Abs((P.x*.124f+P.y*.315f+Field.StartedAt*.79f)%361f);
		if ( Field.Age < .52f ) SatelliteSpatialAudio.Play( "sounds/st_arsenal/" + Field.SoundKey + ".sound", P );
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}

	internal int Request( bool hasCamera, Vector3 eye )
	{
		float d = (eye - P).Length;
		if ( !hasCamera || d > 14200f ) return _requested = 0;
		int limit = Kind switch {
			StBomb.Napalm => 348, StBomb.Cluster => 312, StBomb.Smoke => 146,
			StBomb.Flare => 89, StBomb.Flash => 78, StBomb.Pressure => 304, StBomb.Storm => 257,
			StBomb.Vortex => 233, StBomb.Emp => 185, StBomb.Blast => 284, _ => 222 };
		if ( d > 5200f ) limit /= 2;
		return _requested = limit;
	}

	internal void ApplyBudget( int total, int budget )
	{
		_allowed = total > budget ? _requested * budget / total : _requested;
	}

	private Layer Open( int slot )
	{
		var key = TextureKey( slot );
		var texture = Texture.Load( "textures/st_arsenal/" + key + ".vtex" );
		if ( !texture.IsValid() || texture.IsError ) return null;
		if(slot==6 && texture.SequenceCount!=6)return null;
		var layer = new Layer();
		var n = Node( key );
		var fx = layer.Fx = n.Components.Create<ParticleEffect>();
		fx.Lifetime = new ParticleFloat( Field.Life + 1f, Field.Life + 1f );
		fx.MaxParticles = 360;
		fx.ApplyShape = false; fx.ApplyRotation = false; fx.ApplyAlpha = false; fx.ApplyColor = false;
		var sprite = n.Components.Create<ParticleSpriteRenderer>();
		sprite.ParticleEffect = fx;
		sprite.Sprite = Sprite.FromTexture( texture );
		sprite.Lighting = false;
		sprite.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		sprite.DepthFeather = slot == 4 ? .8f : (Kind == StBomb.Napalm && slot == 1 ? 32f : slot == 1 ? 9f : 22f);
		sprite.Additive = slot == 1 || slot == 3;
		if(slot==3) sprite.DepthFeather=76f;
		if(slot==6) { sprite.DepthFeather=28f; sprite.CameraFadeNear=5f; sprite.CameraFadeFar=48f; }
		_layers[slot] = layer;
		return layer;
	}

	private void Dot( int slot, Vector3 at, float width, float height, Color tint, float opacity, float roll = 0f, int seq = 0, float phase = 0f )
	{
		if ( _left <= 0 || opacity < .005f || width < .1f || height < .1f ) return;
		var layer = _layers[slot] ?? Open( slot );
		if ( layer is null ) return;
		if ( layer.Used == layer.Pool.Count )
		{
			var particle = layer.Fx.Emit( at, 0f );
			if ( particle is null ) return;
			layer.Pool.Add( particle );
		}
		var p = layer.Pool[layer.Used++];
		p.Position = at;
		if(slot==6) { p.Sequence=seq; p.SequenceTime=new Vector3(0f,Sat(phase)*.96f,0f); }
		p.Size = new Vector3( width, height, width );
		p.Angles = new Angles( 0f, 0f, roll );
		p.Color = tint; p.Alpha = Sat( opacity );
		_left--;
	}

	private void Stroke( List<Vector3> points, float width, Color color, float alpha )
	{
		if ( alpha < .02f || width <= 0f || _lines >= _paths.Length || _allowed < 3 ) return;
		var path = _paths[_lines];
		if ( !path.IsValid() )
		{
			path = Node( "Transient arc" ).Components.Create<LineRenderer>();
			path.UseVectorPoints = true; path.CastShadows = false;
			path.Lighting = false; path.Additive = true;
			_paths[_lines] = path;
		}
		_lines++;
		path.Enabled = true;
		path.VectorPoints = points;
		path.Width = width;
		path.Color = color.WithAlpha( Sat( alpha ) );
	}

	// A soft wave front made of overlapping vapour. Sample the full circumference even at low LOD.
	private void Shock( Vector3 center, float radius, float t, Color tint, float width, float strength )
	{
		if ( t <= 0f || t >= 1f || _left < 3 ) return;
		int count = _left >= 130 ? 36 : _left >= 62 ? 25 : _left / 3;
		float spread = Ease(Kind==StBomb.Wave ? t : t*1.54f) * radius;
		for ( int i=0; i<count; i++ )
		{
			float h = Hash( i * 19 );
			var pos = center + Dir( i * 360f/count ) * spread * (.952f+.091f*h) + U * (8f+h*radius*.032f);
			float w = (.235f+.19f*h) * radius * (.39f + t);
			Plume(2,pos,w*1.71f,w*width*1.31f,tint,strength*(1f-t*t)*.58f,h*32f-16f,.12f+.64f*t+.1f*h);
		}
	}

	private void Bolt( Vector3 a, Vector3 b, int seed, float strength )
	{
		if ( strength <= .01f || _allowed < 3 ) return;
		var pts = new List<Vector3>();
		var span = (b-a).Length;
		for ( int j = 0; j <= 13; j++ )
		{
			float t = j / 13f;
			var h = Hash( seed + j * 13 + (int)(_age * 24f) * 37 );
			pts.Add( a + (b-a) * t + (Dir( h * 811f ) + U * (h-.5f)) * (span * t * (1f-t) * .32f) );
		}
		Stroke( pts, 6.7f * strength, new Color( .74f, .98f, 2.4f ), strength );
		if ( strength <= .34f ) return;
		var fork = new List<Vector3>();
		int index = 4 + seed % 4;
		var side = Dir( seed*137f + _age * 128f );
		for ( int j=0; j<6; ++j )
			fork.Add( pts[index+j] + side * (span * j * .036f) + U * (span*j*.018f*Hash(seed+j)) );
		Stroke( fork, strength*3.1f, new Color( .32f,.71f,1.42f ), strength*.79f );
		Dot( 3, pts[index], span*.23f, span*.21f, Blue, strength*.65f );
	}

	private void Lamp( Vector3 at, float radius, Color tint, float power )
	{
		if ( power < .02f || _allowed < 12 || SatelliteVfxSettings.GetQuality() == 0 ) return;
		if ( !_light.IsValid() )
		{
			_light = Node( "Short throw" ).Components.Create<PointLight>();
			_light.Shadows = false; _light.FogStrength = 0f;
		}
		_showLight = true; _light.WorldPosition = at; _light.Radius = radius;
		_light.LightColor = new Color( tint.r * power, tint.g * power, tint.b * power );
	}

	private void Sparks( Vector3 at, int count, float age, float span, float reach, float lift, Color tint, bool bright )
	{
		if ( age < 0f || age > span ) return;
		for ( int i=0; i<count && _left>0; i++ )
		{
			float h = Hash( i ), b = Hash( i * 17 + 3 );
			float t = age / (span * (.52f + .48f * h));
			if ( t >= 1f ) continue;
			var radial = Dir( i * 137.5f );
			float z = 4f * t * (1f-t) * lift * (.19f + b);
			var pos = at + radial * reach * Ease( t ) * (.28f + h * .72f) + U * z;
			float w = (.014f + b * .033f) * reach;
			Dot( bright ? 3 : 4, pos, w, w * (bright ? 1.8f : .91f), tint, 1f - t*t, i * 113f + t * 280f );
		}
	}

	// The phase follows each lobe, rather than a single playback clock per impact.
	private void Front( Vector3 center, float t, float reach, float height, Color tint, int count, int slot=5, int site=0 )
	{
		if(t<=0f || t>=1f)return;
		int desired=count>30?30:count;
		if(_cloudActive && Kind!=StBomb.Storm && Kind!=StBomb.Cluster)desired=(desired+1)/2;
		if(desired>_left/2)desired=(_left+1)/2;
		float outwards=Kind==StBomb.Quake ? t : Kind==StBomb.Wave ? Ease(t*1.68f/SatelliteBombField.WaveTransit) : Ease(t*1.76f);
		for(int j=0;j<desired && _left>0;j++)
		{
			float a=Hash(j*59+_seed+site*33), b=Hash(j*11+73+site*17);
			float w=reach*(.17f+.21f*a+.31f*t);
			float age=Sat(t*(.78f+.37f*b));
			float z=w*.062f+height*(.13f+a*.4f)*4f*t*(1f-t);
			var pos=center+Dir(j*137.5f+_seed+site*51f)*reach*(.61f+.37f*b)*outwards+U*z;
			float fade=Sat(t*13f)*Sat((1f-t)*1.71f);
			Plume(slot==0?4:2,pos,w*1.41f,w*(slot==0?1.28f:.93f),tint,fade*(Kind==StBomb.Quake?.33f:slot==2?.32f:.7f),a*41f-21f+t*(14f-28f*b),age*.84f+.066f*b);
		}
	}

	private void Eject( Vector3 at, float t, float scale, int rays, bool hot )
	{
		if(t<=0f || t>=1f)return;
		int steps=_allowed>142?8:4;
		var n=Normal;
		for(int j=0;j<rays && _left>0;j++)
		{
			float h=Hash(j*11+_seed+7), b=Hash(j*21+1);
			float q=t*(1.38f-.51f*h);
			if(q>=1f) continue;
			var radial=Dir(137.51f*j+36f*b+_seed);
			var tangent=radial-n*Vector3.Dot(radial,n);
			var cross=Vector3.Cross(n,tangent);
			float speed=(hot?1.06f:.71f)*(.58f+h*.94f), lift=(hot?.93f:.65f)*(.31f+1.42f*b);
			float opacity=Sat((1f-q)*1.43f);
			for(int k=0;k<steps;k++)
			{
				float u=k/(float)steps;
				float turbulence=Hash(j*37+_seed+k*7);
				float dt=q*(1f-u*.89f);
				float travel=Ease(dt*1.72f);
				float z=scale*lift*(travel-.95f*dt*dt);
				var pos=at+tangent*(scale*travel*speed)+n*z;
				float w=scale*(.038f+u*.181f+q*(.107f+.225f*u))*(.71f+.58f*Hash(j*51+k));
				if(k==0)
				{
					var tip=at+tangent*scale*(travel*speed*1.09f)+n*scale*lift*(travel-.93f*dt*dt);
					Dot(4,tip,w*.35f,w*.52f,Soot,opacity,117f*j+q*294f);
					if(hot)Dot(3,tip,w*1.38f,w*1.24f,Amber,Sat(1f-q*2.7f));
				}
				pos+=(cross*(turbulence-.5f)+n*(Hash(k+j*31)-.6f))*w*(.61f+.86f*q);
				pos+=Vector3.Left*(q*q*w*1.37f);
				float dark=.081f+.24f*u+.096f*turbulence;
				var earth=new Color(dark*1.14f,dark*.89f,dark*.7f);
				float density=opacity*(.33f+.52f*turbulence)*(.53f+.47f*Sat(3f*u));
				Plume(k%3==0?3:2,pos,w*1.96f,w*(1.49f+.78f*turbulence),earth,density,84f*k+137f*j+71f*q,.088f+.41f*u+.37f*q);
				if(k==1 || k==3)
				{
					var fines=pos+cross*w*(b-.5f)-n*w*q*(.33f+1.67f*h);
					Plume(2,fines,w*2.4f,w*2.7f,Dust,opacity*q*(1f-q)*.95f,134f*k-96f*q,.31f+.55f*q);
				}
			}
		}
	}

	private void Bloom( Vector3 at, float t, float scale, bool hot, int count, int site=0 )
	{
		if(t<0f || t>=1f)return;
		float grow=Ease(t*6.6f);
		
		bool small=Kind==StBomb.Cluster || Kind==StBomb.Storm;
		int n=small?7:count>32?21:15;
		if(_cloudActive && !small) n=Kind==StBomb.Napalm?7:0;
		float tilt=site>0?Hash(site*67+_seed)-.5f:0f;
		float lift=site>0?.71f+.69f*Hash(site*39+_seed):1f;
		float arc=site>0?site*136.4f+tilt*97f:0f;
		var drift=site>0?Dir(arc)*(.75f*scale):Vector3.Zero;
		if(hot && !small)
		{
			Dot(3,at+U*scale*.62f,scale*3.85f,scale*1.76f,Amber,.8f*Sat(1f-t*7.9f));
			Dot(3,at+U*scale*.53f,scale*2.41f,scale*1.27f,Color.White,Sat(1f-t*14f));
		}
		for(int i=0;i<n && _left>0;i++)
		{
			float h=Hash(i*17+_seed+site*127), b=Hash(i*19+3+site*29);
			float age=Sat((t-.029f*h)*1.034f);
			float heat=hot?Sat(.93f-age*(Kind==StBomb.Pressure?4.5f:6.11f)+.33f*b+.15f*h):0f;
			float rise=(.29f*grow+Ease(age)*(.73f+1.13f*b)*lift)*scale;
			float width=scale*(.155f+1.21f*grow+.34f*age)*(.66f+.54f*b);
			var side=Dir(i*137.51f+_seed+arc+t*(h-.51f)*28f);
			var pos=at+side*scale*(.14f+.61f*h)*Ease(age*4.85f)+U*rise+Vector3.Forward*scale*age*age*.57f+drift*age;
			float roll=(h-.5f)*(hot?68f:115f)+(b-.5f)*81f*age+tilt*51f;
			float light=.126f+.17f*b+.18f*age;
			var smoke=hot?new Color(light+.51f*heat,light*.912f+.146f*heat,light*.851f+.04f*heat):Dust;
			int cloud=site>0 && i%4==0?3:(i+site)%3==0?4:0;
			Plume(cloud,pos+U*width*.32f,width*(1.47f+.41f*tilt),width*(1.48f-.47f*tilt),smoke,Sat(age*16f)*Sat((1f-age)*1.73f),roll,.037f+.19f*h+.72f*age);
			if(heat>.02f)
			{
				float phase=Sat((1f-heat)*.78f+h*.176f+.098f);
				var edge=pos+side*(width*(.132f+.18f*b))+U*width*(.22f+.2f*Osc(51f*i+178f*t));
				var tint=new Color(.89f+1.16f*heat,.31f+.71f*heat,.194f+.44f*heat);
				Plume(1,edge,width*1.51f,width*1.56f,tint,Sat(heat*1.18f)*(_cloudActive && !small?.52f:1f),roll+23f,phase);
				if(!small && i%4==0) Dot(3,edge,width*1.31f,width,Amber,heat*.23f);
			}
		}
		if(hot && !small && t<.29f)
		{
			// Leading incandescent fragments separate from the slowing smoke.
			int tails=_allowed>200?12:5;
			for(int k=0;k<tails && _left>0;k++)
			{
				float b=Hash(k*3+12), u=t/(.146f+Hash(_seed+k*31)*.133f);
				if(u>=1f) continue;
				var v=Dir(_seed+137.5f*k+19f*b)*scale*(1.89f+.89f*b);
				var up=U*scale*(2.28f+4.49f*Hash(k*41+4));
				float earlier=Sat(u-.067f*(1f-u));
				var tip=at+v*Ease(u)+up*(u*(1f-u));
				var last=at+v*Ease(earlier)+up*(earlier*(1f-earlier));
				float a=Sat(1.3f-1.42f*u);
				Dot(3,tip,scale*.13f,scale*.12f,Amber,a*.91f);
				if(_allowed>80 && (last-tip).LengthSquared>.04f)Stroke(new List<Vector3>{last,tip},scale*.0062f,new Color(2.1f,1.14f,.38f),a*.79f);
			}
		}
		if(!small) Front(at,t*1.29f,scale*1.64f,scale*.37f,Dust,15);
	}

	// Retrace the same channel on the return stroke. Only intensity pulses, not the endpoints.
	private void Arc( Vector3 top, Vector3 bottom, float age, int seed )
	{
		float power=Sat(1.17f-age*4.1f)+Sat(1f-Abs(age-.18f)*17f)*.67f;
		if(power<.04f || _allowed<3) return;
		float span=(bottom-top).Length;
		var path=new List<Vector3>();
		for(int j=0;j<=56;j++)
		{
			float t=j/56f, h=Hash(j+seed*79);
			var bend=Dir(seed*119f)*Osc(t*389f)*.083f+Dir(seed*79f)*Osc(t*892f)*.047f+Dir(h*367f+seed*45f)*(.004f+h*.024f);
			path.Add(top+(bottom-top)*t+bend*(span*4f*t*(1f-t)));
		}
		Stroke(path,16.9f,new Color(.13f,.27f,.73f),power*.23f);
		Stroke(path,5.3f,new Color(2.7f,3.8f,5.9f),power);
		for(int i=0;i<5;i++)
		{
			int baseId=17+i*5;
			var branch=new List<Vector3>();
			var side=Dir(i*137f+seed*142f);
			for(int k=0;k<=10;k++)
			{
				float u=k*.1f;
				var jitter=Dir(k*127f+i*47f)*Hash(i+k*11)*.043f;
				branch.Add(path[baseId]+span*(side*(.35f*u)-U*(.32f*u)+jitter*Ease(u*4f)));
			}
			Stroke(branch,i<2?3.21f:2.16f,new Color(.76f,1.42f,2.1f),power*.92f);
		}
		for(int i=0;i<56;i+=6) Dot(3,path[i],117f,121f,Ice,power*.43f);
		Dot(3,bottom+U*32f,421f,216f,Color.White,power);
		Dot(3,top,632f,342f,Blue,power);
		Lamp(bottom+U*52f,Field.SiteRadius,Ice,13f*power);
	}
	private void Thunder( float t )
	{
		float height=(Field.FlareTop-P).z;
		float rise=Ease(t/.56f);
		var center=P+U*height*rise;
		float open=Ease(t/.81f);
		float fade=Sat((Field.Life-t)/2.78f);
		float charge=0f;
		var arcPoint=center;
		for(int i=Field.Count-1;i>=0;i--)
		{
			float dt=t-Field.Delay(i);
			if(dt<-.19f)continue;
			float flash=Sat(1f-Abs(dt)*3.76f);
			if(flash>charge) { charge=flash; arcPoint=Field.Leaders[i]; }
			if(dt<0f)
			{
				Dot(3,Field.Leaders[i],440f,180f,Blue,flash);
				continue;
			}
			Arc(Field.Leaders[i],Field.Sites[i],dt,i);
		}
		if(t<1.53f)
		{
			Front(P,t/1.53f,Field.Range*.52f,115f,Soot,14,0);
			for(int i=0;i<19;i++)
			{
				float u=i/18f;
				var pos=P+U*height*u*rise+Dir(i*137f+t*291f)*(u*52f);
				Dot(5,pos,148f,219f,new Color(.25f,.31f,.43f),Sat(1.53f-t),i*152f);
				Dot(3,pos,88f,121f,Ice,Sat(.76f-t));
			}
		}
		float depth=MathX.Clamp(height*.45f,16f,248f*Field.ReachScale)*(.17f+.83f*open);
		float width=(584f+820f*Sat(height/(910f*Field.ReachScale)))*Field.ReachScale*(.21f+.79f*open);
		float low=height<557f ? 2f*depth : depth;
		_cloudActive=Volume(2,center-U*low+Vector3.Left*t*12f,new Vector3(width,width*.93f,depth),
			t*.61f,open,charge,fade*open,9.25f,new Vector3(.194f,.221f,.293f));
		if (_cloudActive)
		{
			var offset=arcPoint-_cloud.WorldPosition;
			_cloud.Attributes.Set("CloudArc",new Vector3(Vector3.Dot(offset,_cloud.WorldRotation.Forward)/width,
				Vector3.Dot(offset,_cloud.WorldRotation.Left)/(.93f*width),0f));
		}
		// Wind-driven rain below the cloud; stop the streaks at the impact plane.
		float rain=Sat(t-.59f)*fade*Sat(height/360f);
		if(rain>.01f)
		{
			int drops=_allowed>178?72:24;
			for(int k=0;k<drops && _left>42;k++)
			{
				float h=Hash(k*41+_seed), q=(t*(1.16f+h*.42f)+Hash(k*13))%1f;
				var pos=P+Dir(k*137.5f)*width*(.12f+.63f*Hash(k+61))+U*(height*(.84f-.76f*q))+Vector3.Left*(q*103f);
				Dot(5,pos,11f+9f*h,114f+131f*h,new Color(.23f,.31f,.42f),rain*.46f*Sat(6f*q*(1f-q)),8f);
			}
		}
		int clouds=_cloudActive?0:(_allowed>142?58:23);
		for(int j=0;j<clouds && _left>0;j++)
		{
			float h=Hash(j*17), b=Hash(j+4);
			float w=(264f+213f*h)*(.31f+open*.69f);
			float altitude=(43f+h*115f-b*116f)*open+11f*t;
			if(height<557f)
			{
				float space=Sat(height/558f);
				altitude=-height*(.096f+.25f*h)*open;
				w*=.23f+.71f*space;
			}
			var pos=center+Dir(j*137.5f+t*4f)*(b*open*465f*Field.ReachScale)+U*altitude+Vector3.Left*t*17f;
			float glow=charge*(1f-b)*(.45f+h);
			var tint=new Color(.13f+.13f*h+.47f*glow,.15f+.14f*h+.71f*glow,.2f+.16f*h+1.4f*glow);
			Plume(j%3==0?0:4,pos,w*1.54f,w*1.17f,tint,fade*open*(.94f-.24f*b),(Hash(j*59+_seed)-.5f)*83f+t*(6f-h*10f),.13f+h*.28f+.47f*Sat(t/6.6f));
		}
		for(int i=Field.Count-1;i>=0;i--)
		{
			float dt=t-Field.Delay(i);
			if(dt<0f || dt>=2.6f)continue;
			var dst=Field.Sites[i];
			float splash=Field.SiteRadius;
			Dot(3,dst+U*29f,splash,154f,Blue,Sat(1f-dt*3.8f));
			Sparks(dst,19,dt,.89f,splash*.52f,184f,Amber,true);
			Front(dst,dt/1.53f,splash,133f,Dust,12,5,i+1);
			Bloom(dst,dt/2.6f,splash*.19f,false,9,i+1);
		}
	}

	private void Optical( float age )
	{
		var cam = Scene.Camera;
		if ( _eye != cam ) Detach();
		if ( !cam.IsValid() || age > Field.Life ) { Detach(); return; }
		var delta = P - cam.WorldPosition;
		float strength = Sat( 1f - delta.Length / Field.Range );
		if ( Kind == StBomb.Flash ) strength *= Sat( Vector3.Dot( cam.WorldRotation.Forward, delta.Normal ) * 1.8f );
		if ( Kind == StBomb.Frost )
		{
			float d = delta.Length;
			strength = Field.Ice(d,age)*Sat((Field.Range-d)/43f);
		}
		if ( strength <= .01f ) { Detach(); return; }
		var cover = Scene.Trace.Ray( cam.WorldPosition, P ).IgnoreDynamic().WithoutTags( "satellite_fx", "trigger" ).Run();
		if ( cover.Hit || cover.StartedSolid ) { Detach(); return; }
		if ( _commands is null )
		{
			_filter = Material.FromShader( "shaders/st_bomb_optics.shader" );
			_commands = new CommandList( "ST optical burst" );
		}
		if ( !_filter.IsValid() ) return;
		_commands.Reset();
		_commands.Attributes.GrabFrameTexture( "ColorBuffer" );
		_commands.Attributes.Set( "Bleach", Kind == StBomb.Flash ? strength * Sat( 1f - age/2.1f ) : 0f );
		_commands.Attributes.Set( "Noise", Kind == StBomb.Emp ? strength * Sat( 1f - age/6f ) : 0f );
		_commands.Attributes.Set( "Rime", Kind == StBomb.Frost ? strength : 0f );
		_commands.Blit( _filter );
		if ( _eye == cam ) return;
		_eye = cam; _eye.AddCommandList( _commands, Stage.AfterPostProcess );
	}

	private void Detach()
	{
		if ( _eye.IsValid() && _commands is not null ) _eye.RemoveCommandList( _commands, Stage.AfterPostProcess );
		_eye = null;
	}

	private ModelRenderer _canopy;
	private Vector3 FlareLocation( float t ) => Field.FlareLocation(t);

	private void Silk( Vector3 pos, float t )
	{
		float open=Ease((t-.36f)/.58f)*Sat((Field.Life-t)*1.6f)*Field.CanopyScale;
		if(open<=.001f || _allowed<12)return;
		if(!_canopy.IsValid())
		{
			var model=Model.Load("models/st_arsenal/flare_silk.vmdl");
			if(!model.IsValid() || model.IsError)return;
			_canopy=Node("Flare canopy").Components.Create<ModelRenderer>();
			_canopy.Model=model;
			_canopy.RenderType=ModelRenderer.ShadowRenderType.Off;
		}
		_canopy.Enabled=true;
		var width=171f*open*(.985f+.015f*Osc(t*313f));
		_canopy.WorldPosition=pos;
		_canopy.WorldRotation=new Angles(8f*Osc(151f*t),t*13f,6f*Osc(218f*t)).ToRotation();
		_canopy.LocalScale=new Vector3(width,width,145f*open);
	}

	private readonly Vector3[] _ground = new Vector3[26];
	private readonly bool[] _onGround = new bool[26];
	private bool _sampled;
	// Contact points are shared by all phases of an event and sampled once.
	private void SampleGround()
	{
		if(_sampled)return;
		_sampled=true;
		var pivot=P+U*18f;
		for(int j=0;j<_ground.Length;j++)
		{
			float h=Hash(j*11+_seed);
			var point=pivot+Dir(_seed+137.5f*j)*(Field.Range*(.09f+.81f*h));
			var wall=Scene.Trace.Ray(pivot,point).IgnoreDynamic().WithoutTags("satellite_fx","trigger","player").Run();
			if(wall.Hit || wall.StartedSolid)continue;
			var tr=Scene.Trace.Ray(point,point-U*193f).IgnoreDynamic().WithoutTags("satellite_fx","trigger","player","sky").Run();
			if(!tr.Hit || tr.StartedSolid || tr.Normal.z<.51f)continue;
			_ground[j]=tr.EndPosition;
			_onGround[j]=true;
		}
	}

	// Sparse dust drifts in from the pull boundary, then winds up near the core.
	private float SpiralRadius( float u, float seed )
	{
		float travel=u*(.26f+.74f*u);
		return Field.FieldRadius*(.77f+.23f*seed)*(1f-travel)+97f*travel;
	}

	private void Orbit( float t, float wind )
	{
		if(_allowed<72 || SatelliteVfxSettings.GetQuality()==0)return;
		for(int j=0;j<_debris.Length;j++)
		{
			var bit=_debris[j];
			if(!bit.IsValid())
			{
				var model=Model.Load("models/satellite_support/fx/impact_rubble.vmdl");
				if(!model.IsValid() || model.IsError)return;
				bit=Node("Orbiting debris").Components.Create<ModelRenderer>();
				bit.Model=model;
				bit.Tint=new Color(.18f,.155f,.22f);
				_debris[j]=bit;
			}
			float h=Hash(j*11+_seed);
			float u=(t*(.24f+.093f*h)+Hash(j*71))%1f;
			float angle=j*137.5f+_seed+u*(7f+u*u*159f);
			float width=wind*(18f+39f*h)*Sat(u*7f)*Sat((1f-u)*7f)*Ease(t*4f);
			if(width<.2f)continue;
			var dir=Dir(angle);
			_visibleDebris |= 1<<j;
			bit.WorldPosition=P+dir*(SpiralRadius(u,h)*wind)+U*((.42f*width+u*u*(177f+h*196f))*wind);
			bit.WorldRotation=new Angles(angle,angle*1.72f,j*91f+411f*u).ToRotation();
			bit.LocalScale=new Vector3(width,width*.83f,width*.61f);
		}
	}

	private void Faults( float t )
	{
		SampleGround();
		for(int j=0;j<_ground.Length && _left>2;j++)
		{
			if(!_onGround[j])continue;
			var spot=_ground[j];
			var offset=spot-P;
			float arrival=offset.Length/Field.Range*SatelliteBombField.QuakeTransit;
			float h=Hash(j*13+_seed);
			for(int k=0;k<3;k++)
			{
				if ( offset.Length>Field.Range*(.54f+.23f*k) ) continue;
				float q=(t-arrival-SatelliteBombField.PulseInterval*k)/(.84f+.44f*h);
				if(q<=0f || q>=1f)continue;
				float height=(102f+315f*h)*(1f-k*.18f);
				float w=89f+q*(116f+h*105f);
				var tip=spot+U*height*(Ease(q*2.7f)-q*q)+offset.Normal*(q*121f);
				var pos=spot+(tip-spot)*.54f;
				Dot(5,pos,w,w+height*Ease(q*3.1f),new Color(.39f,.294f,.211f),Sat(q*11f)*Sat((1f-q)*1.8f)*.8f,j*83f);
				Dot(4,tip,w*.14f,w*.21f,Soot,Sat((1f-q)*6f),q*544f+j*57);
			}
		}
	}

	private void Shrapnel( float t )
	{
		for ( int j=0; j<SatelliteBombField.FragmentCount && _left>1; j++ )
		{
			float span=Field.ShardSpan[j], stop=Field.ShardStop[j];
			if ( span<=0f ) continue;
			float q=t/span;
			if ( q<stop )
			{
				var tip=Field.FragmentPoint(j,q);
				var tail=Field.FragmentPoint(j,Sat(q-.14f));
				Stroke(new List<Vector3>{tail,tip},3.2f+1.9f*Hash(j*47+17),Amber,.89f);
				Dot(3,tip,54f,51f,Amber,.89f);
			}
			else if ( t<span*stop+.69f )
			{
				var end=Field.FragmentPoint(j,stop);
				float age=(t-span*stop)/.69f;
				Dot(3,end+U*9f,117f,67f,Amber,Sat(1f-8f*age));
				Dot(5,end+U*(12f+66f*Ease(age)),57f+92f*age,96f+111f*age,Dust,Sat(1f-age)*.86f,j*67);
			}
		}
	}

	private void Draw()
	{
		float t = _age, life = Field.Life, f = t/life, r = Field.Range, reach = Field.ReachScale;
		var origin = P + U * 12f;
		_cloudActive=Atmosphere(t);
		// The fire volume shades the ground behind the flame front itself.
		if ( Kind!=StBomb.Napalm || !_cloudActive ) Contact(t);
		if(Kind==StBomb.Blast || Kind==StBomb.Shard || Kind==StBomb.Wave || Kind==StBomb.Pressure || Kind==StBomb.Quake)
			Rubble(Kind==StBomb.Pressure?t-.46f:t, r*.72f);
		switch ( Kind )
		{
			case StBomb.Flash:
				Dot(3,origin+U*49f,1510f,136f,Color.White,Sat(1.34f-t*4.9f));
				Dot(3,origin+U*39f,1760f,1380f,new Color(1.86f,2.1f,2.54f),Sat(1f-t*4.1f));
				Dot( 3, origin+U*39f, 664f, 534f, new Color(1.43f,1.56f,1.67f), 1f-t*2f );
				Dot( 3, origin, 852f, 38f, Ice, 1f-t*3.1f );
				Plume(2,origin+U*26f,255f,155f,new Color(.84f,.86f,.91f),Sat(1f-t*1.5f),11f,t);
				Sparks( origin, 28, t, .54f, 177f, 62f, Color.White, true );
				Front( P, t/1.24f, 330f*reach, 74f, Ice, 23, 2 );
				Lamp( origin, 570f*reach, Color.White, 17f*Sat( 1f-t*4.5f ) );
				break;
			case StBomb.Smoke:
				if(t<1.6f)
				{
					Front(P,t/1.6f,485f*reach,77f,new Color(.62f,.67f,.71f),27,0);
					Sparks(P,17,t,.73f,267f,109f,Soot,false);
				}
				if (_cloudActive) break;
				for ( int i=0; i<76 && _left>0; i++ )
				{
					float h=Hash(i+_seed), b=Hash(i*17), k=Ease( (t-h*.57f)/2.45f );
					var pos = P + Dir( i*137.5f + t*(b-.5f)*6f ) * (k*r*b*.84f) + U*(k*(38f+h*196f)) + Vector3.Left*t*4f;
					float curl=Hash(i*41+_seed);
					float w=(.52f+h*.33f+curl*.17f)*r*k;
					float alpha=Sat((life-t)/4.1f);
					float roll=151f*curl-73f+(h-.5f)*t*9f;
					var tint=new Color(.58f+h*.26f,.61f+h*.24f,.64f+h*.22f);
					Plume(i%3==0?4:i%3==1?3:0,pos,w*1.58f,w*(1.34f+.47f*b),tint,alpha*(.81f-.39f*b),roll,.054f+.26f*curl+.16f*h+.49f*f);
					if(i%3==1 && _allowed>114)
						Plume(2,pos+Dir(i*137.5f)*w*.15f,w*2.08f,w*1.72f,tint,alpha*.29f,roll*.37f,.14f+.26f*b+.46f*f);
				}
				break;
			case StBomb.Flare:
				var posFlare=FlareLocation(t);
				Silk(posFlare,t);
				Dot( 3, posFlare, 384f, 360f, Amber, Sat((life-t)*2f) );
				Dot( 3, posFlare, 674f, 32f, new Color(2.4f,1.83f,.77f), Sat((life-t)*2f)*.7f );
				Plume(5,posFlare,97f,111f,new Color(3.2f,2.4f,1.6f), Sat((life-t)*2f), t*67f,.18f+.16f*Osc(t*640f));
				Lamp( posFlare, r, new Color(1f,.77f,.52f), (8f+Osc(t*1200f))*Sat(life-t) );
				for( int i=0; i<38; i++ )
				{
					float q=(t*.68f+Hash(i))%1f;
					if(t<q*1.52f)continue;
					var prev=FlareLocation(t-q*1.52f);
					float radius=23f+74f*q;
					Plume(3,prev+Vector3.Left*q*q*187f+U*(q*54f),radius*1.7f,radius*2.08f,new Color(.81f,.75f,.67f),.75f*Sat(1f-q*q)*Sat(life-t),i*77f,q*.79f);
					Dot( 3,posFlare+Dir(i*81)*q*69f-U*q*q*217f,12f,31f,Amber,(1f-q)*Sat(life-t) );
				}
				break;
			case StBomb.Wave:
				Dot(3,origin,815f,134f,Ice,Sat(1f-t*1.48f));
				Eject(origin,t/1.15f,234f*reach,8,false);
				Shock( P, r, t/SatelliteBombField.WaveTransit, new Color(.77f,.78f,.76f), .83f, .39f );
				Front( P, t/1.68f, r, 115f, Dust, _allowed>100 ? 54 : 26 );
				Sparks( origin, 42, t, 1.35f, r, 151f, Soot, false );
				break;
			case StBomb.Shard:
				Shrapnel(t);
				Bloom( P, f, 228f*reach, true, 21 );
				Eject(P,t/1.22f,397f*reach,9,true);
				Front(P,t/1.3f,r,44f,Dust,23);
				Lamp(origin,r,Amber,4f*Sat(1f-t*4.5f));
				Sparks( origin, 44,t,1.35f,r,106f,Color.Black,false );
				Sparks( origin, 31,t,.61f,r*.89f,40f,Amber,true );
				
				break;
			case StBomb.Blast:
				Lamp( origin, r, Amber, 6f*Sat(1f-t*2.7f) );
				Bloom( P, f, 678f*reach, true, 37 );
				Eject(P,t/1.96f,972f*reach,11,true);
				Shock(P,r,t/1.23f,Dust,.58f,.67f);
				Front( P, t/2.36f, r*.8f, 84f, Dust, 36 );
				Sparks( origin, 33, t, 1.66f, r*.61f, 183f, Soot, false );
				break;
			case StBomb.Emp:
				Dot(3,origin+U*86f,622f,575f,Blue,Sat(1.2f-t));
				Dot(3,origin+U*86f,1624f,39f,Ice,Sat(1f-t*.8f));
				Front(P,t/1.6f,r*.61f,175f,new Color(.11f,.22f,.33f),31,5);
				Shock( P, r, t/1.61f, new Color(.14f,.54f,.79f), .74f, .64f );
				for ( int i=0; i<6; i++ )
				{
					float pulse=Sat(1f-Abs((t*1.72f+i*.173f)%1f-.23f)*4.3f);
					bool linked=i<Field.Conducting;
					var end=linked ? Field.Conductors[i] : P+Dir(i*60+_seed+14f*Osc(i*77f))*r*(.36f+.48f*Hash(i+18));
					float power=Sat((life-t)*1.68f)*(.18f+.82f*pulse);
					if(!linked)power*=Sat(1f-t/2.8f);
					Bolt(origin+U*66f,end,i*23,power);
					Dot(3,end,126f,136f,Ice,power);
				}
				Dot(3,origin+U*38f,270f,210f,Blue,Sat(1f-f));
				Sparks( origin, 44, t, 1.54f, r*.52f, 190f, Ice, true );
				Lamp( origin, 510f*reach, Blue, (1.51f+.91f*Osc(627f*t))*Sat(1f-f) );
				break;
			case StBomb.Vortex:
				var sink=origin+U*(118f*reach);
				if( t<SatelliteBombField.CollapseAt )
				{
					float wind = Ease((SatelliteBombField.CollapseAt-t)*2.35f);
					Orbit(t,wind);
					if(!_cloudActive) Dot( 0,sink,318f*wind,321f*wind,Color.Black,1f );
					Lamp(sink,r*.53f,Violet,1.8f*wind);
					int samples = _left*66/100;
					if(samples>156)samples=156;
					// Gravel follows tightening paths, then vanishes into the column.
					for(int j=0;j<27 && _left>5;j++)
					{
						float u=(t*.32f+Hash(j*17))%1f;
						float yaw=j*137.5f+u*(9f+u*u*184f);
						float w=5f+13f*Hash(j*8+9);
						var gravel=P+Dir(yaw)*wind*SpiralRadius(u,Hash(j))+U*(8f+u*u*(119f+Hash(j)*147f));
						Dot(4,gravel,w,w*.64f,Soot,Sat(u*6f)*Sat((1f-u)*7f)*wind,yaw*2f);
					}
					for(int i=0;i<samples && _left>0;i++)
					{
						float q=((i*37f%157f)/157f+t*.314f)%1f, h=Hash(i*9);
						float yaw=i%3*120f+t*8f+q*q*q*205f+h*21f;
						var pos=P+Dir(yaw)*SpiralRadius(q,h)*wind+U*(16f+h*63f+q*q*118f*reach);
						float w=(106f-52f*q+61f*h)*wind*reach;
						float alpha=Sat(q*3.1f)*Sat((1f-q)*6f)*Sat(t*4.6f);
						Plume(i%2==0?2:4,pos,w*1.72f,w*1.51f,new Color(.191f+.16f*(1f-q),.161f+.091f*(1f-q),.19f+.07f*q),alpha*.81f,yaw,.12f+.71f*q);
						if(i%4==0) Dot(3,pos,w*1.12f,w*.61f,Violet,alpha*q*.153f,h*40f-20f);
					}
					Sparks( sink, 26, (SatelliteBombField.CollapseAt-t)%.86f, .86f, r*.76f, 58f, Soot, false );
				}
				else
				{
					float dt=t-SatelliteBombField.CollapseAt;
					Dot(3,sink,1840f,171f,Violet,Sat(1f-dt*3.5f));
					Dot(3,sink,873f,836f,Ice,Sat(1f-dt*4.2f));
					Lamp(sink,r,Violet,8f*Sat(1f-dt*3f));
					Front(P,dt/1.44f,r*.81f,130f,new Color(.31f,.29f,.38f),53);
					Sparks(sink,53,dt,.86f,r*.76f,255f,Ice,true);
				}
				break;
			case StBomb.Cluster:
				Bloom(P,t/1.82f,278f*reach,true,9);
				Lamp(origin,r,Amber,5f*Sat(1f-t*3f));
				for(int j=0;j<Field.Count;j++)
				{
					int i=Field.Count-1-j;
					float dt=t-Field.Delay(i);
					var dst=Field.Sites[i];
					if(dt<0f)
					{
						float q=Sat(t/Field.Delay(i));
						for(int m=0;m<8;m++)
						{
							float u=Sat(q-m*.027f);
							var p=P+(dst-P)*u+U*(4f*Field.ClusterRise[i])*u*(1f-u);
							Dot(m==0?3:5,p,43f+m*6f,55f,m==0?Amber:Soot,1f-m*.12f,m*86f);
						}
					}
					else
					{
						float size=Hash(i*113+_seed);
						float length=2.64f+.67f*Hash(i*17+_seed);
						Dot(3,dst+U*46f,681f*reach,460f*reach,Amber,Sat(1f-dt*4.1f));
						Bloom(dst,dt/length,(249f+113f*size)*reach,true,10,i+1);
						Front(dst,dt/(1.59f+.38f*size),Field.SiteRadius,143f,Dust,9,5,i+1);
						float rise=Sat(dt/length);
						for(int k=0;k<3 && _left>0;k++)
						{
							float h=Hash(i*89+k*29);
							var ground=dst+Dir(137f*k+77f*i)*(92f*Ease(dt)*h)+U*(14f+rise*41f);
							float w=(247f+156f*h)*Ease(dt*3f)*reach;
							Plume(2,ground,w*1.73f,w*.96f,new Color(.334f,.253f,.196f),.76f*Sat(3f*(1f-rise)),11f-23f*h,.12f+.17f*h+.61f*rise);
						}
						if(dt<.15f)Lamp(dst+U*25f,Field.SiteRadius,Amber,6f*Sat(1f-dt*6f));
						Sparks(dst,7,dt,.77f,260f*reach,163f,Amber,true);
					}
				}
				break;
			case StBomb.Napalm: Fireline(t); break;
			case StBomb.Quake:
				Faults(t);
				Eject(P,t/1.56f,539f*reach,5,false);
				for(int i=0;i<3;i++) Front(P,(t-i*SatelliteBombField.PulseInterval)/(SatelliteBombField.QuakeTransit*(.54f+i*.23f)),r*(.54f+i*.23f),431f,Dust,26,0);
				for ( int i=0; i<3; ++i )
					if ( t>i*SatelliteBombField.PulseInterval ) Sparks(P,21,t-i*SatelliteBombField.PulseInterval,1.31f,r*(.42f+.18f*i),592f,Soot,false);
				break;
			case StBomb.Pressure:
				Front(P,t/1.36f,885f*reach,130f,new Color(.87f,.73f,.52f),61,2);
				if(t>.46f)
				{
					float dt=t-.46f;
					Lamp(origin,r,Amber,7f*Sat(1f-dt*1.75f));
					Dot(3,origin+U*113f,3450f,248f,Amber,Sat(1f-dt*3.7f));
					Bloom(P,dt/5.5f,793f*reach,true,46);
					Eject(P,dt/2.3f,1278f*reach,11,true);
					Front(P,dt/2.1f,r,111f,Dust,48);
				}
				break;
			case StBomb.Frost:
				Front(P,t/2f,r,193f,new Color(.48f,.65f,.73f),43,0);
				Sparks(P,45,t,2.28f,723f*reach,326f,Ice,false);
				Dot(3,origin,1213f,245f,Ice,Sat(1f-t*.54f));
				Lamp(origin,r,Ice,7f*Sat(1.2f-t));
				Front(P,t/3.86f,r*.61f,294f,new Color(.35f,.54f,.65f),27,0);
				for(int i=0;i<104 && _left>0;i++)
				{
					float h=Hash(i*23), q=(t*.41f+Hash(i))%1f;
					var pos=P+Dir(i*137.5f+t*6f)*r*h*Ease(t)+U*(q*98f+14f);
					Dot(i%3==0?3:2,pos,i%3==0?23f:138f,i%3==0?24f:75f,Ice,Sat((6.65f-t)/2f)*(1f-q)*.67f,i*88f+t*13f);
				}
				break;
			case StBomb.Storm: Thunder(t); break;
			
		}
	}

	private void Fireline( float t )
	{
		Bloom(P,t/2.63f,416f*SatelliteNapalm.Scale,true,17);
		if(!_fire.IsValid() || _fire.PatchCount==0)return;
		int patches=_fire.PatchCount;
		// Stable patch indices across ignition, established fire and decay.
		int flames=(_allowed*36+99)/100;
		if(flames>patches)flames=patches;
		for(int j=0;j<flames && _left>0;j++)
		{
			int k=j*patches/flames;
			float h=Hash(k+_seed), b=Hash(35*k+37);
			float start=_fire.Start(k), age=t-start;
			var at=_fire.Patch(k);
			if ( t>=_fire.End(k) )
			{
				float steamAge=(t-_fire.End(k))/.86f;
				if ( _fire.Extinguished(k) && steamAge<1f && k%3==0 )
					Plume(2,at+U*(16f+142f*steamAge),142f+113f*steamAge,84f+131f*steamAge,Ice,.55f*(1f-steamAge),h*95f,steamAge);
				continue;
			}
			if(age<=0f)
			{
				float q=Sat(t/(start+.01f));
				var spill=P+(at-P)*q+U*749f*q*(1f-q);
				Dot(3,spill,47f,53f,Amber,.88f);
				if(j%3==0)Plume(1,spill,82f,96f,Amber,.83f,24f*h,.47f*q);
				continue;
			}
			float burn=Sat((_fire.End(k)-t)/1.47f)*Ease(age*6f);
			if ( _cloudActive )
			{
				// Glowing cinders ride the updraft. Only the volume supplies the main flames.
				if ( j%3!=0 || burn<.1f ) continue;
				float u=(age*(.73f+.85f*b)+h)%1f;
				float height=_fire.Size(k)/SatelliteNapalm.Scale*(.75f+3.46f*u+u*h);
				var ember=at+U*height+Field.WorldRotation.Left*height*(.18f+.13f*Osc(k*63f+u*317f))
					+Field.WorldRotation.Forward*(24f*Osc(u*268f+k*11f)+u*u*71f);
				float alpha=burn*Sat((1f-u)*3.7f)*Sat(u*7f);
				Dot(3,ember,6f+7f*b,10f+14f*b,Amber,alpha,17f+11f*Osc(k*57f+u*375f));
				continue;
			}
			float edge=Sat(1f-Abs(Vector3.Dot(at-P,Field.WorldRotation.Forward))/(1150f*SatelliteNapalm.Scale));
			float band=.66f+.18f*Osc(83f*k+87f*t)+.21f*edge;
			float w=_fire.Size(k)*(1.77f+.83f*b);
			float pulse=(age*(.57f+.38f*b)+h)%1f;
			var lean=Vector3.Left*w*(.08f+pulse*.39f);
			float tall=w*(.78f+.89f*h+.22f*Osc(424f*t+k*87f))*band;
			var steam=at+lean+U*tall*(.35f+.48f*pulse);
			var tint=new Color(1.32f+.97f*b,.56f+.43f*h,.26f+.18f*b);
			Plume(5,steam,w*1.36f,tall*1.86f,tint,burn*Sat(6f*pulse)*Sat(4f*(1f-pulse)),h*36f-16f,.097f+.56f*pulse);
			if(j%2==0 || (flames==patches && _allowed>2*patches+_allowed/3))
				Plume(1,at+U*w*.25f,w*1.33f,w*.87f,new Color(1.93f,.89f,.52f),burn*.90f,10f-h*23f,.16f+.33f*b+.089f*Osc(k*41f+242f*t));
			if(j%6==0)Dot(3,at+U*26f,w*1.86f,w*1.19f,Amber,burn*.68f);
		}
		int smoke=_cloudActive?0:_allowed*28/100;
		for(int i=0;i<smoke && _left>0;i++)
		{
			int j=i*patches/smoke;
			if ( t>=_fire.End(j)+2.33f ) continue;
			float age=t-_fire.Start(j);
			if(age<=0f) continue;
			float q=(age*.284f+Hash(59*j))%1f,h=Hash(j*13), b=Hash(j*21+15);
			if(age<q*2.33f || t-q*2.33f>=_fire.End(j))continue;
			float w=174f+q*(297f+b*134f);
			var pos=_fire.Patch(j)+U*(81f+q*(675f+h*196f))+Vector3.Left*(q*q*354f);
			float glow=Sat(1f-q*2.7f);
			float op=Sat((age-q*2.33f)*2.1f)*Sat(16f-t)*Sat(6f*q*(1f-q))*Sat((1f-q)*3.11f);
			float c=.073f+.076f*h+.11f*q;
			Plume(i%3==1?4:0,pos,w*1.26f,w*1.69f,new Color(c+.39f*glow,c*.95f+.113f*glow,c*.93f),op,h*53f-26f+16f*q,.033f+h*.16f+q*.69f);
		}
		Lamp(P+U*92f,718f*SatelliteNapalm.Scale,Amber,(2.21f+.24f*Osc(t*357f))*Sat(14f-t)*_fire.Heat);
	}

	private readonly ModelRenderer[] _shells = new ModelRenderer[32];
	private int _iceCount, _quakes;
	private float _iceTick;

	private void Crystal( Vector3 center, Vector3 size, Rotation rotation, float fade )
	{
		if ( _iceCount >= _shells.Length || fade <= 0f ) return;
		var mesh = _shells[_iceCount];
		if ( !mesh.IsValid() )
		{
			var model = Model.Load( "models/st_arsenal/crystal.vmdl" );
			if ( !model.IsValid() || model.IsError ) return;
			mesh = Node( "Ice shell" ).Components.Create<ModelRenderer>();
			mesh.Model = model;
			SatelliteFxMesh.ConfigureProxy( mesh );
			_shells[_iceCount] = mesh;
		}
		_iceCount++;
		mesh.Enabled = true;
		mesh.WorldRotation = rotation;
		mesh.WorldPosition = center;
		mesh.GameObject.LocalScale = size * (.84f + .16f * fade);
		mesh.Attributes.Set( "FrostCenter", center );
		mesh.Attributes.Set( "FrostPhase", new Vector3( fade, 4f / size.z, 0f ) );
	}

	private void IceShells()
	{
		if ( _age < _iceTick ) return;
		_iceTick = _age + .05f;
		_iceCount = 0;
		if ( _age < 6.7f && _allowed > 0 )
		{
			foreach ( var player in Scene.GetAllComponents<Player>() )
			{
				if ( !player.Active || player.Health <= 0f || player.IsSpawnProtected || player.GetComponentInParent<BaseChair>().IsValid() ) continue;
				if ( !player.Controller.IsValid() || !player.Controller.Body.IsValid() || !player.Controller.Body.MotionEnabled || player.Controller.Body.Tags.Has( "noclip" ) ) continue;
				var center = player.WorldPosition + U * 32f;
				if ( !Field.Inside( center ) || Scene.Camera.IsValid() && (Scene.Camera.WorldPosition - center).Length < 58f ) continue;
				var d = (center-P).Length;
				float fade = Field.Ice(d,_age);
				Crystal( center, new Vector3( 56, 55, 86 ), player.WorldRotation, fade );
				for ( int j = 0; j < 3 && _iceCount < 16; ++j )
				{
					float yaw = j * 120f + 32f;
					Crystal( center - U * 21f + Dir( yaw ) * 23f, new Vector3( 18f, 19f, 37f + 8f*j ), new Angles( 20f, yaw, 0f ).ToRotation(), fade );
				}
			}
			foreach ( var body in Scene.Get<SatelliteMapSystem>().Cache.Bodies )
			{
				if ( _iceCount >= _shells.Length ) break;
				if ( !body.IsValid() || !body.Active || !body.MotionEnabled || body.GameObject.Tags.Has("satellite_fx") || body.GetComponentInParent<Player>().IsValid() ) continue;
				var centerOfMass=SatelliteBombField.Center(body);
				var d = (centerOfMass-P).Length;
				if ( d >= Field.Range || _age <= Field.FreezeAt(d) || _age >= Field.ThawAt(d) ) continue;
				var mesh = body.GetComponent<ModelRenderer>();
				if ( !mesh.IsValid() || !mesh.Model.IsValid() || mesh.Model.IsError ) continue;
				var bounds = mesh.Model.Bounds;
				var size = bounds.Size * mesh.WorldScale.Abs();
				if ( size.Length < 8f || size.Length > 800f || !Field.Inside( centerOfMass ) ) continue;
				float fade = Field.Ice(d,_age);
				Crystal( mesh.WorldTransform.PointToWorld( bounds.Center ), size * 1.32f + new Vector3(7,7,13), mesh.WorldRotation, fade );
			}
			if ( _allowed >= 42 && SatelliteVfxSettings.GetQuality()>0 )
			{
				SampleGround();
				int limit = _allowed >= 145 ? 26 : 11;
				for ( int i=0; i<limit && _iceCount<_shells.Length; ++i )
				{
					if ( !_onGround[i] ) continue;
					var spot = _ground[i];
					float d=(spot-P).Length, dir=i*137.5f+_seed;
					float h=Hash(43*i+_seed);
					float grow=Ease((_age-Field.FreezeAt(d))/.4f);
					float fade=Sat((Field.ThawAt(d)-_age)/.77f);
					float height=(91f+269f*h*h)*grow*fade;
					if ( height<3f ) continue;
					float width=height*(.26f+.29f*Hash(i+18));
					Crystal(spot+U*height*.34f, new Vector3(width,width*.83f,height),
						new Angles(13f+20f*h,dir,6f).ToRotation(),fade*grow);
				}
			}
		}
		for ( int i=_iceCount; i<_shells.Length; ++i )
			if ( _shells[i].IsValid() ) _shells[i].Enabled=false;
	}

	private void Tremors( SatelliteStrikeSystem system )
	{
		if ( !Scene.Camera.IsValid() || _quakes >= 7 ) return;
		float distance = (Scene.Camera.WorldPosition - P).Length;
		float t = _age - SatelliteBombField.PulseInterval * _quakes - Sat(distance/Field.Range)*SatelliteBombField.QuakeTransit;
		if ( t < 0f ) return;
		_quakes++;
		if ( t > .48f || system is not null && !system.TryReserveImpactShake() ) return;
		float power = (.36f + 1.12f * Sat(1f-distance/6400f)) * (1f-.095f*(_quakes-1));
		Scene.Camera.AddShake( power, _quakes%2==0 ? 8f : 13f, .55f );
	}

	protected override void OnUpdate()
	{
		if ( !Field.IsValid() || Time.Now < _next ) return;
		_age=Field.Age;
		if ( _age < 0f ) return;
		bool nearFlame = Kind==StBomb.Napalm && _allowed>=92 && _requested>=300;
		_next=Time.Now+(_age<1.6f || nearFlame ? .016f : _age<8f || _cloudActive ? .033f : .058f);
		var system=Scene.Get<SatelliteStrikeSystem>();
		if ( _requested==0 && Time.Now >= _recheck ) { _recheck=Time.Now+.48f; system?.InvalidatePyroBudget(); }
		system?.RefreshPyroBudget();
		if ( system is null ) _allowed=Request( Scene.Camera.IsValid(), Scene.Camera.IsValid()?Scene.Camera.WorldPosition:P );
		_left=_allowed;
		_cloudActive=false;
		_lines=0;
		_showContact=false;
		_showLight=false;
		_visibleDebris=0;
		foreach ( var layer in _layers ) if ( layer is not null ) layer.Used=0;
		if ( Kind == StBomb.Flash || Kind == StBomb.Emp || Kind == StBomb.Frost ) Optical( _age );
		if ( _left>0 && _age<Field.Life ) Draw();
		if(_cloud.IsValid() && _cloud.Enabled!=_cloudActive) _cloud.Enabled=_cloudActive;
		if(_contact.IsValid() && _contact.Enabled!=_showContact) _contact.Enabled=_showContact;
		if(_light.IsValid() && _light.Enabled!=_showLight) _light.Enabled=_showLight;
		if(_canopy.IsValid() && (_allowed<12 || _age>=Field.Life)) _canopy.Enabled=false;
		for(int j=0;j<_debris.Length;j++)
		{
			var bit=_debris[j];
			bool visible=(_visibleDebris & (1<<j))!=0;
			if(bit.IsValid() && bit.Enabled!=visible) bit.Enabled=visible;
		}
		for( int i=_lines; i<_paths.Length; i++ ) if ( _paths[i].IsValid() ) _paths[i].Enabled=false;
		foreach ( var layer in _layers )
		{
			if ( layer is null ) continue;
			for( int i=layer.Used; i<layer.Previous; i++ ) layer.Pool[i].Alpha=0f;
			layer.Previous=layer.Used;
		}
		if ( Kind == StBomb.Frost ) IceShells();
		if ( Kind == StBomb.Quake ) Tremors( system );
		else if ( !_shake && Scene.Camera.IsValid() && _age > (Kind==StBomb.Pressure?.46f:Kind==StBomb.Vortex?SatelliteBombField.CollapseAt:.06f) )
		{
			_shake=true;
			float power=Kind switch { StBomb.Pressure=>1.25f, StBomb.Blast=>.85f, StBomb.Wave=>.63f, StBomb.Vortex=>.84f, _=>0f };
			float strength=power*Sat(1f-(Scene.Camera.WorldPosition-P).Length/(Field.Range*2.5f));
			if ( strength>.04f && (system is null || system.TryReserveImpactShake()) ) Scene.Camera.AddShake(strength,15f,.46f);
		}
	}
	protected override void OnDisabled() => Detach();
	protected override void OnDestroy()
	{
		Detach();
		_fuelMap?.Dispose();
		_fuelMap=null;
		Scene.Get<SatelliteStrikeSystem>()?.InvalidatePyroBudget();
	}
}
