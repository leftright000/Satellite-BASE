using Sandbox;

// Integration adapter. All existing fire support assets and their budgets remain owned by that system.
public sealed class AircraftEffects : Component
{
	private GameObject _smoke;
	private GameObject _fire;
	private TimeUntil _sampleIn;
	private GameObject _engineAnchor;

	protected override void OnStart()
	{
		foreach ( var child in GameObject.GetAllObjects( false ) )
			if ( child.Name == "effect_engine" ) { _engineAnchor = child; break; }
	}
	private GameObject EngineAnchor()
	{
		if ( _engineAnchor.IsValid() )
			for ( var parent = _engineAnchor; parent.IsValid(); parent = parent.Parent )
				if ( parent == GameObject ) return _engineAnchor;
		return null;
	}

	public static GameObject Present( Scene scene, Vector3 position, SatelliteFx effect, float duration, float size, Vector3 direction = default, string audioOverride = null, bool silentAudio = false, string sustainAudio = null, GameObject ignoreHull = null )
	{
		if ( !Networking.IsHost || scene is null ) return null;
		using var scope = scene.Push();
		var visual = Sandbox.GameObject.Clone( "effects/satellite_strike_presentation.prefab", new Transform( position ), null, false, "Aircraft ability effect" );
		if ( !visual.IsValid() ) return null;
		var presentation = visual.GetComponent<SatelliteStrikePresentation>( true );
		if ( !presentation.IsValid() ) { visual.Destroy(); return null; }
		visual.Flags |= GameObjectFlags.NotSaved;
		presentation.Effect = (int)effect;
		presentation.Duration = duration;
		presentation.Size = size;
		presentation.StartedAt = Time.Now;
		presentation.FullVolume = effect == SatelliteFx.BombImpact;
		presentation.AudioOverride = audioOverride;
		if ( audioOverride == "airframe_wreck" && ignoreHull.IsValid() )
		{
			presentation.AirframeBreakup = true;
			var source = ignoreHull.GetComponent<AircraftController>();
			if ( source.IsValid() ) presentation.BreakupVelocity = source.Velocity;
		}
		if ( effect is SatelliteFx.RocketImpact or SatelliteFx.ShellImpact || audioOverride == "airframe_wreck" )
		{
			var trace = scene.Trace.Ray( position, position + Vector3.Down * MathX.Clamp( size * .82f, 32f, 132f ) )
				.IgnoreDynamic().WithoutTags( "player", "trigger", "satellite_fx", "sky" );
			if ( ignoreHull.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( ignoreHull );
			var floor = trace.Run();
			presentation.AirBurst = !floor.Hit && !floor.StartedSolid;
		}
		presentation.SilentAudio = silentAudio;
		presentation.SustainAudio = sustainAudio;
		if ( effect == SatelliteFx.TracerImpact && direction.LengthSquared > .01f )
		{
			presentation.BulletDust = true;
			presentation.SurfaceNormal = direction.Normal;
		}
		else if ( effect != SatelliteFx.ScreenSmoke && direction.LengthSquared > .01f ) visual.WorldRotation = Rotation.LookAt( direction.Normal );
		visual.Enabled = true;
		visual.NetworkSpawn( true, null );
		return visual;
	}

	private AircraftController _craft;
	private AircraftDamageSystem _damage;
	private bool _flowActive;
	private readonly ModelRenderer[] _flows = new ModelRenderer[4];

	private readonly ModelRenderer[] _cores = new ModelRenderer[4];

	private void JetCore( int index, Vector3 start, float diameter, float load, float burner )
	{
		var core = _cores[index];
		if ( load < .08f )
		{
			if ( core.IsValid() ) core.Enabled = false;
			return;
		}
		if ( !core.IsValid() )
		{
			var obj = new GameObject( GameObject, true, "Turbine glow" );
			obj.NetworkMode = NetworkMode.Never;
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			core = _cores[index] = SatelliteFxMesh.AddGlow( obj );
			if ( !core.IsValid() ) return;
		}
		core.Enabled = true;
		core.LocalPosition = start + Vector3.Forward * 2f;
		core.LocalRotation = Rotation.Identity;
		core.Attributes.Set( "TurbineRadius", diameter * .5f );
		core.Attributes.Set( "ExhaustOrigin", core.WorldPosition );
		core.Attributes.Set( "ExhaustAxis", WorldRotation.Forward );
		var heat = load * load;
		var tint = new Vector3( 1f, .09f + heat * .15f + burner * .34f, .035f + burner * .13f );
		SatelliteFxMesh.Glow( core, new Vector3( 9f, diameter, diameter ), tint, heat * (1.18f + burner * 1.9f) );
	}

	private void UpdateFlow( bool visible, GameObject anchor )
	{
		if ( !_craft.IsValid() ) _craft = GetComponent<AircraftController>();
		var craft = _craft;
		if ( !craft.IsValid() || !visible || craft.Spool < .08f )
		{
			if ( !_flowActive ) return;
			foreach ( var plume in _flows ) if ( plume.IsValid() ) plume.Enabled = false;
			foreach ( var core in _cores ) if ( core.IsValid() ) core.Enabled = false;
			_flowActive = false;
			return;
		}
		_flowActive = true;
		bool rotor = craft.Configuration.Rotorcraft;
		bool prop = craft.Kind == AircraftKind.Bomber;
		float power = MathX.Clamp( craft.Spool, 0f, 1f );
		float thrust = MathX.Clamp( craft.Throttle, 0f, 1f );
		for ( int i = 0; i < (rotor ? 2 : _damage.MotorCount); i++ )
		{
			var mesh = _flows[i];
			int mask = rotor ? 3 : prop ? 3 << (2 + 2*i) : 0;
			float motor = rotor ? _damage.AvailablePower * _damage.RotorStrength( 0 ) : _damage.Output( i );
			if ( rotor && !_damage.TailDrive )
				motor = _damage.AvailablePower * (_damage.RotorStrength( 0 ) + _damage.RotorStrength( 1 )) * .5f;
			if ( motor <= .001f || (mask != 0 && (craft.LostRotors & mask) == mask) )
			{
				if ( mesh.IsValid() ) mesh.Enabled = false;
				if ( _cores[i].IsValid() ) _cores[i].Enabled = false;
				continue;
			}
			if ( !mesh.IsValid() )
			{
				var obj = new GameObject( GameObject, true, "Engine airflow" );
				obj.NetworkMode = NetworkMode.Never;
				obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				mesh = _flows[i] = SatelliteFxMesh.AddAirflow( obj );
				if ( !mesh.IsValid() ) continue;
			}
			var start = rotor ? new Vector3( craft.Kind == AircraftKind.Ka50 ? 73f : 43f, i == 0 ? 155f : -155f, 104f ) : _damage.EnginePoint( i );
			if ( !rotor && !prop )
			{
				float diameter = craft.Kind == AircraftKind.Fighter3 ? 33f : craft.Kind == AircraftKind.Fighter2 ? 26f : 21f;
				JetCore( i, start, diameter, power * (.21f + .79f * thrust) * motor * _damage.EngineHealth, craft.Afterburner );
			}
			float length = rotor ? 195f : prop ? 390f : 54f + 157f * power * (.22f + .78f * thrust + .65f * craft.Afterburner);
			float width = rotor ? 150f : prop ? 183f : craft.Kind == AircraftKind.Fighter3 ? 55f : 43f;
			var axis = rotor ? Vector3.Up : Vector3.Forward;
			mesh.Enabled = true;
			mesh.LocalRotation = rotor ? Rotation.FromPitch( -90f ) : Rotation.Identity;
			mesh.LocalPosition = start - axis * (length * .46f);
			mesh.Attributes.Set( "ExhaustOrigin", mesh.WorldPosition );
			mesh.Attributes.Set( "ExhaustAxis", WorldRotation * axis / length );
			mesh.GameObject.LocalScale = new Vector3( length, width, width ) / mesh.Model.Bounds.Size;
			mesh.Attributes.Set( "AirSpeed", power * (rotor || prop ? .24f * motor : (.44f + 1.13f * thrust + .64f * craft.Afterburner) * motor * _damage.EngineHealth) );
		}
	}

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying ) return;
		if ( !_flowActive && (float)_sampleIn > 0f ) return;
		if ( !_damage.IsValid() ) _damage = GetComponent<AircraftDamageSystem>();
		var damage = _damage;
		var camera = Scene.Camera;
		var anchor = EngineAnchor();
		var visible = damage.IsValid() && camera.IsValid() && (camera.WorldPosition - WorldPosition).LengthSquared < (damage.Falling ? 18000f * 18000f : 8000f * 8000f);
		if ( !damage.IsValid() ) return;
		UpdateFlow( visible && !damage.Destroyed, anchor );
		if ( visible && damage.Falling ) Trail( WorldPosition + WorldRotation * damage.Tear );
		if ( (float)_sampleIn > 0f ) return;
		_sampleIn = .067f;
		int hot = visible ? damage.HottestMotor() : -1;
		var smoking = visible && !damage.Destroyed && (damage.EngineHealth < .6f || hot >= 0);
		var point = anchor.IsValid() ? anchor.WorldPosition : WorldPosition + WorldRotation.Up * 28f;
		if ( hot >= 0 ) point = WorldPosition + WorldRotation * damage.EnginePoint( hot );
		else if ( smoking && damage.Falling ) point = WorldPosition + WorldRotation * damage.Tear;
		_smoke = Stock( _smoke, smoking && (!damage.Falling || SatelliteVfxSettings.GetQuality() < 2), "particles/smoke.prefab", point );
		_fire = Stock( _fire, visible && damage.Burning, "particles/fire.prefab", point );
	}

	private SatelliteSmokeTrail _plume;
	private Vector3 _previous;
	private TimeUntil _nextPuff;
	private void Trail( Vector3 origin )
	{
		if ( SatelliteVfxSettings.GetQuality() < 2 ) return;
		if ( !_plume.IsValid() )
		{
			var obj = new GameObject( true, "Falling aircraft smoke" );
			obj.NetworkMode = NetworkMode.Never;
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			obj.Tags.Add( "satellite_fx" );
			_plume = obj.AddComponent<SatelliteSmokeTrail>();
			_plume.Configure( new Color( .074f, .067f, .062f, 1.72f ), 1.65f, 78f, 152f, 38 );
			_previous = origin;
		}
		var delta = origin - _previous;
		if ( delta.LengthSquared < 34f * 34f && (float)_nextPuff > 0f ) return;
		int samples = (int)MathX.Clamp( delta.Length / 47f + 1f, 1f, 4f );
		for ( int i = 1; i <= samples; i++ ) _plume.Emit( _previous + delta * ((float)i / samples), delta.LengthSquared > 1f ? delta.Normal : Vector3.Up );
		_previous = origin;
		_nextPuff = .047f;
	}

	private GameObject Stock( GameObject effect, bool show, string path, Vector3 origin )
	{
		if ( !show )
		{
			if ( effect.IsValid() ) effect.Destroy();
			return null;
		}
		if ( effect.IsValid() ) { effect.WorldPosition = origin; return effect; }
		using var scope = Scene.Push();
		var part = Sandbox.GameObject.Clone( path, new Transform( origin ), null, false, "Aircraft engine FX" );
		if ( !part.IsValid() ) return null;
		part.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		part.NetworkMode = NetworkMode.Never;
		part.Parent = GameObject;
		part.WorldPosition = origin;
		part.Enabled = true;
		return part;
	}
}

