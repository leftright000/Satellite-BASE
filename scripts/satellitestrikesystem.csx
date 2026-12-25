using Sandbox;
using Sandbox.Npcs;
using System;

public enum SatelliteCall
{
	Artillery,
	Rockets,
	Helicopter,
	Bombing,
	Cloud
}

public sealed class SatelliteAttackProfile
{
	// Repeated passes overlap. Keep the impact spacing and damage at the centre unchanged.
	internal const float BombScale = 1.55f;
	public int Rounds;
	public int BurstSize;
	public float FirstShot;
	public float Interval;
	public float BurstInterval;
	public float FlightTime;
	public float PassTime;
	public float EntryDelay;
	public float Linger;
	public float Spread;
	public float LineHalfWidth;
	public float HitRadius;
	public float Radius;
	public float ImpactSize;
	public float Damage;
	public float Force;

	public float ShotAt( int index ) => BurstSize > 0
		? FirstShot + (index / BurstSize) * BurstInterval + (index % BurstSize) * Interval
		: FirstShot + index * Interval;

	public float ImpactAt( int index ) => EntryDelay + ShotAt( index ) + FlightTime;
	public float FlyoverEnd => EntryDelay + PassTime;

	public float EndAt
	{
		get
		{
			var lastImpact = ImpactAt( Rounds - 1 ) + Linger;
			return FlyoverEnd > lastImpact ? FlyoverEnd : lastImpact;
		}
	}
	public float AreaRadius => new Vector2( Spread, LineHalfWidth ).Length + Radius;

	internal Vector3 ImpactOffset( int index, Vector3 heading, float radial, float lateral )
	{
		// Sample a different part of each sector on the host; no guaranteed center hit.
		var sector = index / 2 + index % 2 * ((Rounds + 1) / 2);
		var angle = (sector + lateral * 0.29f) * 360f / Rounds;
		return (Rotation.FromYaw( angle ) * heading) * (Spread * (0.68f + radial * 0.32f));
	}

	public static SatelliteAttackProfile For( SatelliteCall call )
	{
		switch ( call )
		{
			case SatelliteCall.Artillery:
				return new SatelliteAttackProfile { Rounds = 8, FirstShot = 2.4f, Interval = 2.15f,
					 FlightTime = 1.35f, Spread = 860f, Radius = 338f, ImpactSize = 155f, Damage = 122f, Force = 1.0f };
			case SatelliteCall.Rockets:
				return new SatelliteAttackProfile { Rounds = 8, BurstSize = 4, FirstShot = 3.4f, Interval = 0.49f,
					BurstInterval = 4.7f, FlightTime = 1.55f, Spread = 970f, Radius = 403f, ImpactSize = 175f, Damage = 146f, Force = 1.12f };
			case SatelliteCall.Helicopter:
				return new SatelliteAttackProfile { Rounds = 88, BurstSize = 22, FirstShot = 6.8f, Interval = 0.023f,
					BurstInterval = 2.1f, EntryDelay = 7f, PassTime = 20f, Spread = 900f, Damage = 30f, HitRadius = 14f };
			case SatelliteCall.Bombing:
				return new SatelliteAttackProfile { Rounds = 12, FirstShot = 5.15f, Interval = 0.42f, FlightTime = 2.3f,
					EntryDelay = 7f, PassTime = 18f, Spread = 3100f,
					Radius = 1140f * BombScale, ImpactSize = 360f * BombScale, Damage = 530f, Force = 1.25f };
			default:
				return new SatelliteAttackProfile { Rounds = 6, FirstShot = 3.2f, Interval = 1.26f, FlightTime = 1.85f,
					Linger = 17f, Spread = 1140f, Radius = 475f * BombScale, Damage = 8f };
		}
	}
}

// A component keeps receiving fixed updates when Breen reloads a scene system.
// The host owns one clock for the whole queue, independent of the caller and relay.
public sealed class SatelliteStrikeClock : Component
{
	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost ) Scene.Get<SatelliteStrikeSystem>()?.Advance( this );
	}
}

public sealed class SatelliteStrikeSystem : GameObjectSystem
{
	internal const int Cooldown = 15;
	internal const int Accepted = 0;
	internal const int InvalidTarget = -1;

	private const int CallSlots = 128;
	private const int RoundSlots = 512;
	private const int EffectSlots = 128;
	private const int ScarSlots = 96;
	private const int PyroParticleBudget = 1536;
	private const int PropellerCount = 8;
	// PhysicsBodyType.Static is not exported by name to Breen scripts.
	private const int StaticPhysicsBody = 0;
	private readonly string[] _callers = new string[CallSlots];
	private readonly double[] _callTimes = new double[CallSlots];
	private readonly SatelliteRound[] _rounds = new SatelliteRound[RoundSlots];
	private readonly SatelliteFlyover[] _flyovers = new SatelliteFlyover[EffectSlots];
	private readonly SatelliteCloud[] _clouds = new SatelliteCloud[EffectSlots];
	private readonly GameObject[] _scars = new GameObject[ScarSlots];
	private int _roundCount;
	private int _flyoverCount;
	private int _cloudCount;
	private int _scarCursor;
	private float _nextShakeAt;
	private readonly System.Collections.Generic.List<SatellitePyroImpact> _cloudBudgetItems = new();
	private readonly System.Collections.Generic.List<SatelliteGasVent> _ventBudgetItems = new();
	private readonly System.Collections.Generic.List<SatelliteBombDisplay> _bombBudgetItems = new();
	private readonly System.Collections.Generic.List<SatelliteBombDust> _dustBudgetItems = new();
	private bool _pyroBudgetDirty;
	private bool _hasPyroClouds;
	private float _nextPyroRefresh;
	private int _visualSequence = 317;
	private readonly GameObject[] _gunReportSources = new GameObject[CallSlots];
	private readonly float[] _gunReportTimes = new float[CallSlots];
	private int _gunReportCursor;

	private SatelliteStrikeClock _clock;
	private readonly SatelliteGroundBullet[] _bullets = new SatelliteGroundBullet[128];
	private int _bulletCount;
	private void AdvanceBullets()
	{
		for ( var i = _bulletCount - 1; i >= 0; --i )
		{
			var b = _bullets[i];
			var step = MathX.Clamp( b.Speed * Time.Delta, 0f, b.Remaining );
			var from = b.Start + b.Direction * b.Traveled;
			var ray = Scene.Trace.Ray( from, from + b.Direction * step ).UseHitboxes().WithoutTags( "trigger", "satellite_fx", "sky" );
			if ( b.Mount.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( b.Mount );
			if ( b.Shooter.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( b.Shooter );
			var hit = ray.Run();
			b.Traveled += step;
			b.Remaining -= step;
			var stop = hit.Hit ? hit.EndPosition : from + b.Direction * step;
			var clipped = hit.StartedSolid ? null : PartHit( from, stop, b.Shooter, b.Mount, true, b.Twin );
			if ( clipped != null )
			{
				b.Traveled -= step - (clipped.Point - from).Length;
			}
			else if ( hit.Hit && !hit.StartedSolid )
			{
				GroundHit( hit, b.Start, b.Shooter, b.Mount, b.Twin );
			}
			else if ( !hit.StartedSolid && b.Remaining > 0f ) continue;
			if ( b.Tracer.IsValid() && (clipped != null || hit.Hit) && b.Tracer.GetComponent<SatelliteStrikePresentation>() is { } fx
				&& b.Traveled + 64f < fx.Size ) b.Tracer.Destroy();
			_bullets[i] = _bullets[--_bulletCount];
			_bullets[_bulletCount] = null;
		}
	}

	public SatelliteStrikeSystem( Scene scene ) : base( scene ) { }

	internal void EnsureClock()
	{
		if ( !Networking.IsHost || _clock.IsValid() || (_roundCount == 0 && _flyoverCount == 0 && _cloudCount == 0 && _bulletCount == 0) ) return;
		using ( Scene.Push() )
		{
			var root = new GameObject( true, "Satellite support clock" );
			root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
			_clock = root.Components.Create<SatelliteStrikeClock>();
		}
	}

	internal void InvalidatePyroBudget() => _pyroBudgetDirty = true;

	internal void RefreshPyroBudget()
	{
		if ( !_pyroBudgetDirty && (!_hasPyroClouds || Time.Now < _nextPyroRefresh) ) return;
		_pyroBudgetDirty = false;
		_nextPyroRefresh = Time.Now + 0.30f;
		var camera = Scene.Camera;
		var hasCamera = camera.IsValid();
		var eye = hasCamera ? camera.WorldPosition : Vector3.Zero;
		var total = 0;
		var active = 0;
		_cloudBudgetItems.Clear();
		foreach ( var cloud in Scene.GetAllComponents<SatellitePyroImpact>() )
		{
			if ( !cloud.Active ) continue;
			_cloudBudgetItems.Add( cloud );
			var requested = cloud.Request( hasCamera, eye );
			if ( requested > 0 ) active++;
			total += requested;
		}
		_ventBudgetItems.Clear();
		foreach ( var vent in Scene.GetAllComponents<SatelliteGasVent>() )
		{
			if ( !vent.Active ) continue;
			_ventBudgetItems.Add( vent );
			var requested = vent.Request();
			if ( requested > 0 ) active++;
			total += requested;
		}
		_dustBudgetItems.Clear();
		foreach ( var dust in Scene.GetAllComponents<SatelliteBombDust>() )
		{
			if ( !dust.Active ) continue;
			_dustBudgetItems.Add( dust );
			var requested = dust.Request();
			if ( requested > 0 ) active++;
			total += requested;
		}
		_bombBudgetItems.Clear();
		foreach ( var burst in Scene.GetAllComponents<SatelliteBombDisplay>() )
		{
			if ( !burst.Active ) continue;
			_bombBudgetItems.Add( burst );
			var requested = burst.Request( hasCamera, eye );
			if ( requested > 0 ) active++;
			total += requested;
		}
		_hasPyroClouds = active > 0;
		var quality = SatelliteVfxSettings.GetQuality();
		var particleBudget = quality == 0 ? 96 : quality == 1 ? 384 : quality == 2 ? 1024 : PyroParticleBudget;
		// Finish the shared allocation before any cloud samples its particles.
		foreach ( var cloud in _cloudBudgetItems )
			if ( cloud.Active ) cloud.ApplyBudget( total, active, particleBudget );
		foreach ( var vent in _ventBudgetItems )
			if ( vent.Active ) vent.ApplyBudget( total, particleBudget );
		foreach ( var burst in _bombBudgetItems )
			if ( burst.Active ) burst.ApplyBudget( total, particleBudget );
		_bombBudgetItems.Clear();
		foreach ( var dust in _dustBudgetItems )
			if ( dust.Active ) dust.ApplyBudget( total, particleBudget );
		_cloudBudgetItems.Clear();
		_ventBudgetItems.Clear();
		_dustBudgetItems.Clear();
	}

	internal bool TryReserveImpactShake()
	{
		if ( Time.Now < _nextShakeAt ) return false;
		_nextShakeAt = Time.Now + 0.32f;
		return true;
	}

	// Read by the requesting weapon immediately after the synchronous host call returns.
	internal Vector2 LastImpactTimes { get; private set; }
	internal int TryCall( Player player, SatelliteCall call, Vector3 markedPoint, float capturedAt )
	{
		if ( !Networking.IsHost || !player.IsValid() || (!player.IsLocalPlayer && player.Network.Owner is null) )
			return InvalidTarget;

		var callerSlot = -1;
		var callerId = player.Network.Owner is { } connection ? $"{connection.Id}" : "listen-host";
		for ( var i = 0; i < CallSlots; i++ )
		{
			var remaining = Cooldown - (RealTime.Now - _callTimes[i]);
			if ( _callers[i] == callerId && remaining > 0 )
				return MathX.CeilToInt( (float)remaining );
			if ( callerSlot == -1 && (_callers[i] is null || remaining <= 0) )
				callerSlot = i;
		}
		var profile = SatelliteAttackProfile.For( call );
		if ( callerSlot == -1 || (call != SatelliteCall.Helicopter && _roundCount + profile.Rounds > RoundSlots) ||
			(profile.PassTime > 0f && _flyoverCount >= EffectSlots) ||
			(call == SatelliteCall.Cloud && !CanQueueClouds( profile.Rounds )) )
			return InvalidTarget;

		var map = Scene.Get<SatelliteMapSystem>();
		map?.EnsureCapture();
		if ( map is null || !map.HasStation || !float.IsFinite( capturedAt ) ||
			capturedAt > Time.Now + 2f || capturedAt < Time.Now - 60f ||
			!map.TryValidateMark( player.GameObject, markedPoint, capturedAt, out var center ) ) return InvalidTarget;

		using ( Scene.Push() )
			if ( !QueueCall( call, profile, center, player.GameObject ) ) return InvalidTarget;
		EnsureClock();
		_callers[callerSlot] = callerId;
		_callTimes[callerSlot] = RealTime.Now;
		return Accepted;
	}

	private bool CanQueueClouds( int count )
	{
		var occupied = _cloudCount + count;
		for ( var i = 0; i < _roundCount; i++ )
			if ( _rounds[i].Call == SatelliteCall.Cloud ) occupied++;
		return occupied <= EffectSlots;
	}

	private bool QueueCall( SatelliteCall call, SatelliteAttackProfile profile, Vector3 center, GameObject player )
	{
		LastImpactTimes = new Vector2( profile.ImpactAt( 0 ), profile.ImpactAt( profile.Rounds - 1 ) );
		var heading = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward;
		var across = new Vector3( -heading.y, heading.x, 0f );
		var kit = FindVisualKit( call );
		SatelliteFlyover pass = profile.PassTime > 0f ? AddFlyover( center, heading, across, profile, call == SatelliteCall.Helicopter, kit ) : null;
		if ( profile.PassTime > 0f && pass is null ) return false;
		if ( call == SatelliteCall.Helicopter )
		{
			pass.GunProfile = profile;
			pass.AttackCenter = center;
			pass.AimPoint = center;
			pass.Attacker = player;
			return true;
		}
		var before = _roundCount;
		for ( var index = 0; index < profile.Rounds; index++ )
		{
			var shotAt = profile.ShotAt( index );
			var delay = profile.EntryDelay + shotAt;
			var round = new SatelliteRound
			{
				Call = call, Delay = delay, Profile = profile, Player = player,
				FollowUp = index > 0 && (call == SatelliteCall.Cloud || call == SatelliteCall.Bombing || (call == SatelliteCall.Rockets && index % profile.BurstSize != 0)),
				SequenceIndex = index, VisualScale = Game.Random.Float( 0.82f, 1.17f ),
				VisualKit = kit,
				BurstLead = call == SatelliteCall.Bombing ? index == 0 : profile.BurstSize > 0 && index % profile.BurstSize == 0
			};

			if ( call == SatelliteCall.Bombing )
			{
				if ( !PrepareBomb( round, pass, shotAt, center.z ) ) continue;
			}
			else
			{
				var offset = profile.ImpactOffset( index, heading, Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ) );
				var impact = center + offset;
				var map = Scene.Get<SatelliteMapSystem>();
				// Keep scatter on real surfaces at cliffs and map edges. The confirmed
				// center is the last fallback, never an arbitrary coordinate in the air.
				round.End = center;
				for ( var trim = 0; trim < 5; trim++ )
				{
					if ( map.WithinMap( impact, 32f ) && TrySurfaceBelow( impact, out var surface ) )
					{
						round.End = surface;
						break;
					}
					impact = Vector3.Lerp( center, impact, .5f );
				}
				if ( !TryAirEntry( center, heading, round ) ) continue;
			}
			round.LaunchOrigin = call == SatelliteCall.Artillery ? SurfaceBelow( round.Start.WithZ( center.z ) ) + Vector3.Up * 52f : round.Start;
			var arrival = delay + round.FlightTime;
			var first = _roundCount == before || arrival < LastImpactTimes.x ? arrival : LastImpactTimes.x;
			var last = _roundCount == before || arrival > LastImpactTimes.y ? arrival : LastImpactTimes.y;
			LastImpactTimes = new Vector2( first, last );
			_rounds[_roundCount++] = round;
		}
		if ( _roundCount == before && pass is not null ) _flyovers[--_flyoverCount] = null;
		return _roundCount > before;
	}

	private bool PrepareBomb( SatelliteRound round, SatelliteFlyover pass, float shotAt, float targetHeight )
	{
		var side = round.SequenceIndex % 2 == 0 ? 1f : -1f;
		round.Carrier = pass;
		round.Start = pass.BayAt( shotAt, side );
		round.DropVelocity = pass.DropVelocityAt( shotAt, side );
		round.DropGravity = Scene.PhysicsWorld.Gravity.z < -1f ? Scene.PhysicsWorld.Gravity.z : -850f;
		var maxTime = SatelliteRound.DropTimeToHeight( round.Start.z - targetHeight + 3800f, round.DropVelocity.z, round.DropGravity );
		var clearance = Scene.Trace.Sphere( 26f, round.Start, round.Start + round.DropVelocity.Normal * 48f )
			.IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
		if ( clearance.StartedSolid || clearance.Hit ) return false;
		var previous = round.Start;
		var previousTime = 0f;
		round.FlightTime = maxTime;
		// Predict contact for the tablet and the whistle, using the same curve as the visual.
		// The fixed update still traces for moving objects that enter the path.
		for ( var time = 0.08f; time <= maxTime + 0.08f; time += 0.08f )
		{
			var endTime = time < maxTime ? time : maxTime;
			var next = round.DropPositionAt( endTime );
			var hit = Scene.Trace.Ray( previous, next ).IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( hit.StartedSolid ) return false;
			if ( hit.Hit )
			{
				var fraction = MathX.Clamp( (hit.EndPosition - previous).Length / (next - previous).Length, 0f, 1f );
				round.FlightTime = previousTime + (endTime - previousTime) * fraction;
				return true;
			}
			if ( endTime == maxTime ) break;
			previous = next;
			previousTime = endTime;
		}
		return false;
	}

	private bool TryAirEntry( Vector3 center, Vector3 heading, SatelliteRound round )
	{
		var call = round.Call;
		var index = round.SequenceIndex;
		var distance = call == SatelliteCall.Artillery ? 4050f : call == SatelliteCall.Rockets ? 2670f : 2260f;
		var altitude = call == SatelliteCall.Artillery ? 1480f : call == SatelliteCall.Rockets ? 1150f : 910f;
		var map = Scene.Get<SatelliteMapSystem>();
		for ( var attempt = 0; attempt < 20; attempt++ )
		{
			if ( attempt == 6 || attempt == 12 ) distance *= .45f;
			// A scattered point can be under an overhang even if the mark is in the open.
			// Only after exhausting the original approaches, retry inside the same sector.
			if ( attempt == 16 )
			{
				var inset = Vector3.Lerp( center, round.End.WithZ( center.z ), .5f );
				round.End = TrySurfaceBelow( inset, out var surfaceNearMark ) ? surfaceNearMark : center;
				distance *= .55f;
			}
			if ( attempt == 18 ) round.End = center;
			var course = Rotation.FromYaw( attempt * 53f ) * heading;
			var side = Vector3.Cross( Vector3.Up, course );
			var probe = center - course * distance + side * ((index % 4 - 1.5f) * 74f);
			if ( !map.WithinMap( probe, 55f ) ) continue;
			var below = Scene.Trace.Ray( map.BelowSky( probe + Vector3.Up * 3820f, Vector3.Down ), probe + Vector3.Down * 1210f )
				.IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			var surface = below.Hit && !below.StartedSolid ? below.EndPosition.z : center.z;
			var entry = probe.WithZ( map.LimitAltitude( SatelliteRound.AirEntryHeight( center.z, surface, altitude ), 80f ) );
			if ( entry.z < surface + 64f || entry.z < center.z + 64f ) continue;
			var clearance = Scene.Trace.Sphere( 34f, entry, entry + course * 198f )
				.WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( clearance.Hit || clearance.StartedSolid ) continue;
			round.Start = entry;
			round.DropGravity = Scene.PhysicsWorld.Gravity.z;
			round.FlightTime = SatelliteRound.TravelTime( call, entry, round.End, round.DropGravity, round.Profile.FlightTime );
			if ( call == SatelliteCall.Artillery || call == SatelliteCall.Cloud )
			{
				// Bound the top of the curve as well as both endpoints on maps with sky collision.
				var top = entry.z > round.End.z ? entry.z : round.End.z;
				var rise = -.125f * round.DropGravity * round.FlightTime * round.FlightTime;
				var room = map.LimitAltitude( top + rise, 36f ) - top;
				if ( rise > room && rise > 0f ) round.DropGravity *= MathX.Clamp( room / rise, 0f, 1f );
			}
			if ( ClearApproach( round ) ) return true;
		}
		return false;
	}

	// A clear launch point can still be behind a tower. Test the actual visual curve
	// against static scenery. Live collisions (including vehicles) remain authoritative.
	private bool ClearApproach( SatelliteRound round )
	{
		var previous = round.Start;
		for ( var step = 1; step <= 12; step++ )
		{
			var next = round.PositionAt( step / 12f );
			var hit = Scene.Trace.Ray( previous, next ).IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( hit.StartedSolid ) return false;
			if ( hit.Hit ) return (hit.EndPosition - round.End).LengthSquared < 96f * 96f;
			previous = next;
		}
		return true;
	}

	private Vector3 SurfaceBelow( Vector3 point ) => TrySurfaceBelow( point, out var surface ) ? surface : point;

	private bool TrySurfaceBelow( Vector3 point, out Vector3 surface )
	{
		var origin = Scene.Get<SatelliteMapSystem>().BelowSky( point + Vector3.Up * 512f, Vector3.Down );
		var hit = Scene.Trace.Ray( origin, point + Vector3.Down * 6200f )
			.IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
		surface = hit.EndPosition;
		return hit.Hit && !hit.StartedSolid;
	}

	private void AdvanceHelicopterFire( SatelliteFlyover pass )
	{
		var profile = pass.GunProfile;
		var age = pass.FlightAge;
		if ( !pass.Attacker.IsValid() ) return;
		for ( var budget = 0; budget < 5 && pass.NextShot < profile.Rounds; budget++ )
		{
			var index = pass.NextShot;
			var time = profile.ShotAt( index );
			if ( time > age ) return;
			pass.NextShot++;
			if ( age - time > 0.16f ) continue;

			var muzzle = pass.MuzzleAt( time );
			if ( pass.GunTarget.IsValid() && (!IsLivingTarget( pass.GunTarget ) || time >= pass.TrackUntil ||
				!InGunArea( pass, pass.GunTarget.WorldPosition )) )
				pass.GunTarget = null;
			if ( time >= pass.NextSearch && !pass.GunTarget.IsValid() )
			{
				pass.GunTarget = FindGunTarget( pass, muzzle );
				pass.TrackUntil = time + 1.24f;
				pass.NextSearch = time + (pass.GunTarget.IsValid() ? 1.45f : 0.25f);
			}
			var locked = pass.GunTarget.IsValid();
			var desired = locked ? GunTargetPoint( pass.GunTarget ) : pass.AttackCenter +
				(pass.End - pass.Start).WithZ( 0f ).Normal * ((index / profile.BurstSize - 1.5f) * 116f);
			var radius = SatelliteFlyover.GunDispersion( index, locked );
			pass.AimPoint = Vector3.Lerp( pass.AimPoint, desired, locked ? 0.31f : 0.21f );
			var scatter = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * radius;
			var target = pass.AimPoint + scatter;
			var radial = (target - pass.AttackCenter).WithZ( 0f );
			var limit = profile.Spread - 26f;
			if ( radial.LengthSquared > limit * limit )
				target = (pass.AttackCenter + radial.Normal * limit).WithZ( target.z );
			if ( !locked || radius > 45f ) target = SurfaceBelow( target ) + Vector3.Up * 16f;
			var direction = (target - muzzle).Normal;
			var end = target + direction * 240f;
			var hit = Scene.Trace.Ray( muzzle, end ).UseHitboxes().IgnoreGameObjectHierarchy( pass.Visual )
				.IgnoreGameObjectHierarchy( pass.Attacker ).WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( hit.StartedSolid ) continue;
			if ( hit.Hit && hit.GameObject.IsValid() )
			{
				var damageable = hit.GameObject.GetComponentInParent<Component.IDamageable>();
				if ( damageable is Component victim && !victim.GameObject.Tags.Has( "friendly" ) )
				{
					if ( !MountVehicleHit( hit.GameObject, hit.EndPosition, muzzle, pass.Attacker, pass.Visual, 0, "st_support_gun" ).IsValid() )
						ApplyDirectHit( damageable, hit.EndPosition, muzzle, profile.Damage, profile.HitRadius, pass.Attacker, pass.Visual );
				}
			}
			if ( index % 3 == 0 ) SpawnGunTracer( muzzle, hit.Hit ? hit.EndPosition : end );
			if ( hit.Hit && index % 7 == 0 )
				SpawnImpactPresentation( hit.EndPosition + hit.Normal * 2f, SatelliteFx.TracerImpact, 31f, hit.Normal );
		}
	}

	private GameObject FindGunTarget( SatelliteFlyover pass, Vector3 muzzle )
	{
		GameObject closest = null;
		foreach ( var player in Scene.GetAllComponents<Player>() )
			if ( player.IsValid() && player.Enabled && player.Health > 0f )
				closest = PreferGunTarget( pass, player.GameObject, muzzle, closest );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc.IsValid() && npc.Enabled && npc.Health > 0f && npc is Component.IDamageable )
				closest = PreferGunTarget( pass, npc.GameObject, muzzle, closest );
		return closest;
	}

	private GameObject PreferGunTarget( SatelliteFlyover pass, GameObject actor, Vector3 muzzle, GameObject closest )
	{
		if ( actor == pass.Attacker || actor.Tags.Has( "friendly" ) || !InGunArea( pass, actor.WorldPosition ) ) return closest;
		var location = GunTargetPoint( actor );
		var range = (actor.WorldPosition - pass.AttackCenter).LengthSquared;
		if ( closest.IsValid() && range >= (closest.WorldPosition - pass.AttackCenter).LengthSquared ) return closest;
		var check = Scene.Trace.Ray( muzzle, location ).IgnoreGameObjectHierarchy( actor )
			.IgnoreGameObjectHierarchy( pass.Visual ).IgnoreGameObjectHierarchy( pass.Attacker )
			.WithoutTags( "trigger", "satellite_fx" ).Run();
		return check.Hit || check.StartedSolid ? closest : actor;
	}

	private static bool InGunArea( SatelliteFlyover pass, Vector3 position )
	{
		var offset = position - pass.AttackCenter;
		var reach = pass.GunProfile.Spread * 0.73f;
		return (offset.WithZ( offset.z * 1.3f )).LengthSquared <= reach * reach;
	}

	private static bool IsLivingTarget( GameObject actor )
	{
		var player = actor.GetComponent<Player>();
		if ( player.IsValid() ) return player.Enabled && player.Health > 0f;
		var npc = actor.GetComponent<BaseNpc>();
		return npc.IsValid() && npc.Enabled && npc.Health > 0f;
	}

	private static Vector3 GunTargetPoint( GameObject actor )
	{
		var controller = actor.GetComponent<PlayerController>( true );
		return actor.WorldPosition + Vector3.Up * (controller.IsValid() ? controller.CurrentHeight * 0.57f : 24f);
	}

	private GameObject SpawnGunTracer( Vector3 from, Vector3 to, float duration = .125f, int signature = 0 )
	{
		var delta = to - from;
		if ( delta.LengthSquared < 64f ) return null;
		var tracer = CreatePresentation( "Minigun tracer", from, SatelliteFx.Tracer, duration, delta.Length );
		if ( !tracer.IsValid() ) return null;
		tracer.WorldRotation = Rotation.LookAt( delta.Normal );
		tracer.GetComponent<SatelliteStrikePresentation>( true ).MountFx = signature;
		tracer.Enabled = true;
		tracer.NetworkSpawn( true, null );
		return tracer;
	}

	// Only the arrival cue needs a flight estimate. Physical hits are still swept every fixed tick.
	private float ApproachTime( GameObject owner, GameObject shooter, Vector3 start, Vector3 velocity, bool arc )
	{
		var gravity = arc ? Scene.PhysicsWorld.Gravity : Vector3.Zero;
		var last = start;
		var count = arc ? 120 : 1;
		var step = 12f / count;
		for ( int i = 1; i <= count; i++ )
		{
			var next = SatelliteAircraftProjectile.DropAt( gravity, start, velocity, i * step );
			var hit = Scene.Trace.Ray( last, next ).IgnoreGameObjectHierarchy( owner ).IgnoreGameObjectHierarchy( shooter )
				.WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( hit.StartedSolid ) return 0f;
			if ( hit.Hit ) return step * (i - 1 + hit.Fraction);
			last = next;
		}
		return 0f;
	}

	internal bool GroundShell( GameObject mount, GameObject shooter, Vector3 start, Vector3 direction, bool mortar, float elevation )
	{
		if ( !Networking.IsHost || !mount.IsValid() || !shooter.IsValid() ) return false;
		var gun = mount.GetComponent<SatelliteGroundWeapon>();
		if ( !gun.IsValid() ) return false;
		var signature = gun.Variant > 0 ? gun.Variant : mortar ? (gun.LightMortar ? 5 : 3) : 4;
		var grenade = signature == 8;
		var velocity = direction * (grenade ? 4810f : SatelliteAircraftProjectile.GroundSpeed( mortar, elevation ));
		var round = new SatelliteRound { Call = SatelliteCall.Artillery, Player = shooter, Start = start,
			MountFx = signature, LaunchOrigin = start, FlightTime = grenade ? 8f : 12f, VisualScale = grenade ? .17f : signature == 7 ? .62f : mortar ? .48f : .76f };
		if ( !grenade ) round.ContactSeconds = ApproachTime( mount, shooter, start, velocity, mortar );
		var projectile = CreateProjectile( round, velocity );
		if ( !projectile.IsValid() ) return false;
		projectile.Components.Create<SatelliteAircraftProjectile>().Initialize( mount, shooter, round.Call, velocity, grenade ? 4 : mortar ? 2 : 3 );
		SpawnLaunchReport( round, !string.IsNullOrWhiteSpace( gun.ReportSound ) ? gun.ReportSound : grenade ? "mount_ags17" : signature == 7 ? "mount_flak88" : signature == 5 ? "mount_light_mortar" : mortar ? "mount_mortar" : "mount_field", direction );
		return true;
	}


	public bool AircraftFire( int store, Vector3 point, Vector3 forward, Vector3 velocity, GameObject aircraft, GameObject pilot )
	{
		if ( !Networking.IsHost ) return false;
		var weapon = (SatelliteAirWeapon)store;
		if ( weapon is SatelliteAirWeapon.Rockets or SatelliteAirWeapon.Bombs )
		{
			var bomb = weapon == SatelliteAirWeapon.Bombs;
			var launch = bomb ? aircraft.WorldPosition - aircraft.WorldRotation.Up * 17f : point;
			var clearance = Scene.Trace.Sphere( 4f, launch, launch + (bomb ? Vector3.Down : forward) * 12f )
				.IgnoreGameObjectHierarchy( aircraft ).IgnoreGameObjectHierarchy( pilot ).WithoutTags( "trigger", "satellite_fx" ).Run();
			if ( clearance.StartedSolid || clearance.Hit ) return false;
			using ( Scene.Push() )
			{
				var call = bomb ? SatelliteCall.Bombing : SatelliteCall.Rockets;
				var trajectory = bomb ? velocity + Vector3.Down * 65f : forward * 2500f + velocity * .35f;
				var round = new SatelliteRound { Call = call, Start = launch, Player = pilot, VisualScale = .55f, FlightTime = 12f };
				if ( bomb ) round.ContactSeconds = ApproachTime( aircraft, pilot, launch, trajectory, true );
				var visual = CreateProjectile( round, trajectory );
				if ( !visual.IsValid() ) return false;
				var projectile = visual.Components.Create<SatelliteAircraftProjectile>();
				projectile.Initialize( aircraft, pilot, call, trajectory );
				if ( !bomb )
				{
					var report = CreatePresentation( "Aircraft rocket report", point, SatelliteFx.RocketLaunch, 1.4f, 0f );
					if ( report.IsValid() ) { report.Enabled = true; report.NetworkSpawn( true, null ); }
				}
				return true;
			}
		}
		var reportFx = weapon == SatelliteAirWeapon.Cannon ? SatelliteFx.AircraftCannonReport : SatelliteFx.AircraftGunReport;
		var groundMount = aircraft.GetComponent<SatelliteGroundWeapon>();
		if ( groundMount.IsValid() )
		{
			var cannon = weapon == SatelliteAirWeapon.Cannon;
			if ( _bulletCount >= _bullets.Length ) return false;
			var speed = (cannon ? 970f : 850f) / .0254f;
			var distance = 16384f;
			_bullets[_bulletCount++] = new SatelliteGroundBullet
			{
				Mount = aircraft, Shooter = pilot, Start = point, Direction = forward.Normal,
				Speed = speed, Remaining = distance, Twin = cannon
			};
			EnsureClock();
			// Do not draw a beam through cover. Resolve a visual endpoint independently
			// of the host's moving-target sweep and keep the short streak for one frame.
			var browning = groundMount.Variant == 6;
			if ( cannon || (browning ? groundMount.Rounds % 4 == 0 : groundMount.Rounds % 3 == 2) )
			{
				var line = Scene.Trace.Ray( point, point + forward.Normal * distance ).UseHitboxes()
					.IgnoreGameObjectHierarchy( aircraft ).IgnoreGameObjectHierarchy( pilot )
					.WithoutTags( "trigger", "satellite_fx", "sky" ).Run();
				var travel = (line.EndPosition - point).Length / speed;
				_bullets[_bulletCount - 1].Tracer = SpawnGunTracer( point, line.EndPosition,
					travel < .055f ? .055f : travel, browning ? 6 : cannon ? 2 : 1 );
			}
			var report = CreatePresentation( "Ground gun report", point, reportFx, .28f, cannon ? 14f : 9f );
			if ( report.IsValid() )
			{
				report.WorldRotation = Rotation.LookAt( forward );
				report.GetComponent<SatelliteStrikePresentation>( true ).MountFx = browning ? 6 : cannon ? 2 : 1;
				report.GetComponent<SatelliteStrikePresentation>( true ).AudioOverride =
					!string.IsNullOrWhiteSpace( groundMount.ReportSound ) ? groundMount.ReportSound :
					groundMount.Variant == 9 ? "mount_oerlikon" : groundMount.Variant == 10 ? "mount_vierling" :
					browning ? "mount_m2" : cannon ? "mount_twin" : "mount_heavy";
				report.Enabled = true;
				report.NetworkSpawn( true, null );
			}
			return true;
		}
		var end = point + forward * 5200f;
		var hit = Scene.Trace.Ray( point, end ).UseHitboxes().IgnoreGameObjectHierarchy( aircraft )
			.IgnoreGameObjectHierarchy( pilot ).WithoutTags( "trigger", "satellite_fx" ).Run();
		if ( hit.StartedSolid ) return false;
		var stop = hit.Hit ? hit.EndPosition : end;
		var clipped = PartHit( point, stop, pilot, aircraft, false, weapon == SatelliteAirWeapon.Cannon );
		SpawnGunTracer( point, clipped != null ? clipped.Point : stop );
		if ( AircraftGunReportAvailable( aircraft, reportFx ) )
		{
			var sound = CreatePresentation( "Aircraft gun report", point, reportFx, .23f, 0f );
			if ( sound.IsValid() ) { sound.Enabled = true; sound.NetworkSpawn( true, null ); }
		}
		if ( clipped != null ) return true;
		if ( hit.Hit ) SpawnImpactPresentation( hit.EndPosition + hit.Normal * 2f, SatelliteFx.TracerImpact, 17f, hit.Normal );
		if ( hit.Hit && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<Component.IDamageable>() is { } victim )
		{
			bool cannonHit = weapon == SatelliteAirWeapon.Cannon;
			var air = hit.GameObject.GetComponentInParent<AircraftDamageSystem>();
			if ( air.IsValid() && !hit.GameObject.GetComponentInParent<Player>().IsValid() )
			{
				var direct = new DamageInfo( cannonHit ? 39f : 18f, pilot, aircraft ) { Position = hit.EndPosition, Origin = point };
				direct.Tags.Add( "bullet" );
				air.ApplyDamage( direct );
			}
			else ApplyDirectHit( victim, hit.EndPosition, point, cannonHit ? 39f : 18f, cannonHit ? 18f : 10f, pilot, aircraft );
		}
		return true;
	}

	private StPartContact PartHit( Vector3 start, Vector3 stop, GameObject pilot, GameObject source, bool ground, bool cannon )
	{
		var contact = Scene.Get<SatelliteMapSystem>().Cache.TraceParts( start, stop, source, false );
		if ( contact == null ) return null;
		var target = contact.Target;
		var point = contact.Point;
		bool twin = ground && cannon;
		float points = ground ? (twin ? 210f : 39f) : (cannon ? 39f : 18f);
		var direct = new DamageInfo( points, pilot, source ) { Position = point, Origin = start };
		direct.Tags.Add( twin ? "explosion" : "bullet" );
		target.ApplyContact( direct, contact.Hub, contact.Control );
		var normal = (start - stop).Normal;
		SpawnImpactPresentation( point + normal * 2f, SatelliteFx.TracerImpact, twin ? 34f : 17f, normal, true, twin ? 2 : 1 );
		if ( twin )
		{
			var fragments = new DamageInfo( 30f, pilot, source ) { Position = point, Origin = point };
			fragments.Tags.Add( "explosion" );
			RadiusDamage.ApplyDamage( new Sphere( point, 68f ), fragments, .09f, target.GameObject, true );
		}
		return contact;
	}

	// Gameplay values. Resolve a direct hit on the object that the trace touched,
	// even when the centre of a large vehicle is outside the impact sphere.
	// One direct event per trace. Child colliders belong to the same hull, riders do not.
	internal static GameObject MountVehicleHit( GameObject obj, Vector3 point, Vector3 origin, GameObject attacker, GameObject source, int kind, string payload = null )
	{
		if ( !Networking.IsHost || !obj.IsValid() || obj.GetComponentInParent<Player>().IsValid() ) return null;
		var emplacement = obj.GetComponentInParent<SatelliteGroundWeapon>();
		if ( emplacement.IsValid() )
		{
			var root = emplacement.GameObject;
			var damage = new DamageInfo( kind == 2 || kind == 3 ? 500f : kind == 4 ? 106f : kind == 1 ? 88f : 46f, attacker, source )
				{ Position = point, Origin = origin };
			damage.Tags.Add( kind == 0 ? "bullet" : "explosion" );
			emplacement.ApplyMountDamage( damage );
			return root;
		}
		var air = obj.GetComponentInParent<AircraftDamageSystem>();
		var car = obj.GetComponentInParent<FourWheelVehicle>();
		var hull = air.IsValid() ? air.GameObject : car.IsValid() ? car.GameObject : obj.Root;
		if ( !air.IsValid() && !car.IsValid() && !hull.Tags.Has( "vehicle" ) && !hull.Tags.Has( "st_armor" ) && !hull.Tags.Has( "satellite_aircraft" ) ) return null;

		var shell = kind == 2 || kind == 3;
		var points = shell ? (air.IsValid() ? air.MaxHealth * 4f : 10000f) : kind == 4 ? 125f : kind == 1 ? 210f : 39f;
		var hit = new DamageInfo( points, attacker, source ) { Position = point, Origin = origin };
		hit.Tags.Add( kind == 0 ? "bullet" : "explosion" );
		if ( payload is not null )
		{
			hit.Tags.Add( payload );
			if ( air.IsValid() && shell ) hit.Tags.Add( "st_air_direct" );
		}
		if ( air.IsValid() )
		{
			air.ApplyDamage( hit );
			return hull;
		}

		// Respect add-ons with their own health, even if a child has a decorative Prop.
		var receiver = hull.GetComponent<Component.IDamageable>();
		var prop = hull.GetComponent<Prop>();
		if ( car.IsValid() && prop.IsValid() && prop.Health <= 0f && receiver == prop )
		{
			// The stock buggy has an indestructible Prop. Keep its extra state on the car.
			var armor = hull.GetComponent<SatelliteVehicleArmor>();
			if ( !armor.IsValid() ) armor = hull.Components.Create<SatelliteVehicleArmor>();
			armor.Strike( kind, attacker, point );
			return hull;
		}
		if ( receiver is null ) receiver = obj.GetComponentInParent<Component.IDamageable>();
		if ( receiver is null ) return null;
		if ( hull.Tags.Has( "st_armor" ) )
		{
			hit.Damage = payload == "st_support_gun" ? 83f : kind == 3 ? 2450f : kind == 2 ? 1400f : kind == 1 ? 100f : kind == 4 ? 72f : 32f;
			receiver.OnDamage( hit );
			return hull;
		}
		hit.Damage = shell ? (prop.IsValid() ? (prop.Health > 10000f ? prop.Health + 1f : 10000f) : 10000f) : kind == 4 ? 45f : kind == 1 ? 76f : 12f;
		receiver.OnDamage( hit );
		return hull;
	}

	private void GroundHit( SceneTraceResult hit, Vector3 origin, GameObject pilot, GameObject mount, bool twin )
	{
		var position = hit.EndPosition + hit.Normal * 2f;
		var browning = mount.IsValid() && mount.GetComponent<SatelliteGroundWeapon>()?.Variant == 6;
		SpawnImpactPresentation( position, SatelliteFx.TracerImpact, twin ? 34f : browning ? 18f : 15f, hit.Normal, true, twin ? 2 : browning ? 6 : 1 );
		var obj = hit.GameObject;
		var victim = obj.IsValid() ? obj.GetComponentInParent<Component.IDamageable>() : null;
		var hull = MountVehicleHit( obj, hit.EndPosition, origin, pilot, mount, twin ? 1 : 0 );
		var ignore = hull ?? (victim is Component component ? component.GameObject : mount);
		if ( hull is null && victim is not null )
		{
			var points = twin ? 88f : 46f;
			var direct = new DamageInfo( points, pilot, mount ) { Position = hit.EndPosition, Origin = origin };
			direct.Tags.Add( twin ? "explosion" : "bullet" );
			victim.OnDamage( direct );
		}
		if ( !twin ) return;
		var fragments = new DamageInfo( 30f, pilot, mount ) { Position = position, Origin = position };
		fragments.Tags.Add( "explosion" );
		RadiusDamage.ApplyDamage( new Sphere( position, 68f ), fragments, .09f, ignore, true );
	}

	private bool AircraftGunReportAvailable( GameObject source, SatelliteFx effect )
	{
		if ( effect != SatelliteFx.AircraftGunReport ) return true;
		// One authored burst already contains 1.35 seconds of firing. Do not
		// overlap that whole recording on each 0.085-second gameplay shot.
		for ( var i = 0; i < CallSlots; i++ )
		{
			if ( _gunReportSources[i] != source ) continue;
			if ( Time.Now < _gunReportTimes[i] ) return false;
			_gunReportTimes[i] = Time.Now + 1.35f;
			return true;
		}
		_gunReportSources[_gunReportCursor] = source;
		_gunReportTimes[_gunReportCursor] = Time.Now + 1.35f;
		_gunReportCursor = (_gunReportCursor + 1) % CallSlots;
		return true;
	}

	private static void ApplyDirectHit( Component.IDamageable target, Vector3 position, Vector3 origin, float amount,
		float radius, GameObject attacker, GameObject source )
	{
		var damage = new DamageInfo( amount, attacker, source ) { Position = position, Origin = origin };
		damage.Tags.Add( "bullet" );
		if ( radius > 0f )
			RadiusDamage.ApplyDamage( new Sphere( position, radius ), damage, 0.12f, source, true );
		else target.OnDamage( damage );
	}

	internal void Advance( SatelliteStrikeClock clock )
	{
		if ( !Networking.IsHost || clock != _clock ) return;
		AdvanceBullets();
		for ( var i = _flyoverCount - 1; i >= 0; i-- )
		{
			var pass = _flyovers[i];
			var age = pass.FlightAge;
			if ( age < 0f ) continue;
			if ( age >= pass.Duration || (pass.Spawned && !pass.Visual.IsValid()) )
			{
				pass.Visual?.Destroy();
				_flyoverCount--;
				_flyovers[i] = _flyovers[_flyoverCount];
				_flyovers[_flyoverCount] = null;
				continue;
			}
			if ( !pass.Spawned ) SpawnAircraft( pass, age );
			if ( !pass.Visual.IsValid() ) continue;
			pass.Visual.WorldPosition = pass.PositionAt( age );
			pass.Visual.WorldRotation = pass.RotationAt( age );
			if ( pass.GunProfile is not null ) AdvanceHelicopterFire( pass );
			if ( pass.Rotor.IsValid() )
				pass.Rotor.LocalRotation = Rotation.FromAxis( pass.MainAxis, age * 1210f );
			if ( pass.TailRotor.IsValid() )
				pass.TailRotor.LocalRotation = Rotation.FromAxis( Vector3.Up, age * -1980f );
			if ( pass.Propellers is not null )
			{
				for ( var prop = 0; prop < PropellerCount; prop++ )
					if ( pass.Propellers[prop].IsValid() )
						pass.Propellers[prop].LocalRotation = Rotation.FromAxis( Vector3.Forward,
							age * (prop % 2 == 0 ? 945f : -1150f) + prop * 27f );
			}
			if ( pass.LeftBay.IsValid() || pass.RightBay.IsValid() )
			{
				var doors = pass.DoorAngleAt( age );
				if ( doors != pass.LastDoorAngle )
				{
					UpdateBayAudio( pass, doors );
					pass.LastDoorAngle = doors;
					if ( pass.LeftBay.IsValid() ) pass.LeftBay.LocalRotation = Rotation.FromAxis( Vector3.Forward, doors );
					if ( pass.RightBay.IsValid() ) pass.RightBay.LocalRotation = Rotation.FromAxis( Vector3.Forward, -doors );
				}
			}
		}

		for ( var i = _roundCount - 1; i >= 0; i-- )
		{
			if ( !AdvanceRound( _rounds[i] ) ) continue;
			_roundCount--;
			_rounds[i] = _rounds[_roundCount];
			_rounds[_roundCount] = null;
		}

		for ( var i = _cloudCount - 1; i >= 0; i-- )
		{
			var cloud = _clouds[i];
			if ( cloud.Age >= cloud.Profile.Linger || !cloud.Visual.IsValid() )
			{
				cloud.Visual?.Destroy();
				_cloudCount--;
				_clouds[i] = _clouds[_cloudCount];
				_clouds[_cloudCount] = null;
				continue;
			}
			if ( cloud.SinceTick < 0.8f ) continue;
			cloud.SinceTick = 0;
			if ( cloud.Age < 0.8f ) continue;
			DamageCloud( cloud );
		}
		if ( _roundCount == 0 && _flyoverCount == 0 && _cloudCount == 0 && _bulletCount == 0 )
		{
			_clock = null;
			clock.GameObject.Destroy();
		}
	}

	private void UpdateBayAudio( SatelliteFlyover pass, float doors )
	{
		if ( doors > pass.LastDoorAngle && !pass.BayOpenAudioPlayed )
		{
			pass.BayOpenAudioPlayed = true;
			SpawnWorldAudio( "door_open", pass.Visual.WorldPosition );
		}
		else if ( doors < pass.LastDoorAngle && !pass.BayCloseAudioPlayed )
		{
			pass.BayCloseAudioPlayed = true;
			SpawnWorldAudio( "door_close", pass.Visual.WorldPosition );
		}
	}

	private void SpawnWorldAudio( string key, Vector3 position )
	{
		// The existing replicated presentation delivers this observed host event
		// to observers; no local host-only sound or new animation clock is needed.
		var report = CreatePresentation( "Support mechanism report", position, SatelliteFx.ShellLaunch, 1.4f, 0f );
		if ( !report.IsValid() ) return;
		report.GetComponent<SatelliteStrikePresentation>( true ).AudioOverride = key;
		report.Enabled = true;
		report.NetworkSpawn( true, null );
	}

	private bool AdvanceRound( SatelliteRound round )
	{
		if ( !round.Reported )
		{
			var reportAt = round.Delay;
			if ( round.Age < reportAt ) return false;
			var departure = round.PositionAt( 0.018f ) - round.Start;
			var path = Scene.Trace.Sphere( 26f, round.Start, round.Start + departure.Normal * 48f );
			if ( round.Carrier is not null && round.Carrier.Visual.IsValid() ) path = path.IgnoreGameObjectHierarchy( round.Carrier.Visual );
			var clearance = path.WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( clearance.StartedSolid || clearance.Hit ) return true;
			SpawnLaunchReport( round );
			round.Reported = true;
		}
		if ( round.Age < round.Delay ) return false;
		if ( round.Visual is null )
		{
			round.FlightStartsAt = round.Delay;
			round.Visual = CreateProjectile( round );
			round.Previous = round.Start;
		}
		if ( !round.Visual.IsValid() ) return true;

		var progress = MathX.Clamp( ((float)round.Age - round.FlightStartsAt) / round.FlightTime, 0f, 1f );
		var destination = round.PositionAt( progress );
		if ( round.Previous == destination && progress < 1f ) return false;
		var segment = Scene.Trace.Ray( round.Previous, destination ).IgnoreGameObjectHierarchy( round.Visual );
		if ( round.Carrier is not null && round.Carrier.Visual.IsValid() ) segment = segment.IgnoreGameObjectHierarchy( round.Carrier.Visual );
		var hit = segment.WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
		if ( round.Previous != destination ) round.Visual.WorldRotation = Rotation.LookAt( (destination - round.Previous).Normal );
		round.Visual.WorldPosition = hit.StartedSolid ? round.Previous : hit.Hit ? hit.EndPosition : destination;
		round.Previous = destination;
		if ( !hit.Hit && !hit.StartedSolid && progress < 1f ) return false;

		if ( round.Call == SatelliteCall.Bombing && hit.StartedSolid )
		{
			round.Visual.Destroy();
			return true;
		}
		if ( round.Call == SatelliteCall.Bombing && !hit.Hit )
		{
			// Allow the next fixed step to pass the predicted surface instead of exploding in midair.
			var end = round.DropPositionAt( round.FlightTime + 0.065f );
			var back = round.DropPositionAt( round.FlightTime * .99f );
			hit = Scene.Trace.Ray( back, end ).IgnoreGameObjectHierarchy( round.Visual ).WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( !hit.Hit || hit.StartedSolid ) { round.Visual.Destroy(); return true; }
			round.Visual.WorldPosition = hit.EndPosition;
		}
		var surfaceNormal = hit.Hit && !hit.StartedSolid && hit.Normal.LengthSquared > 0.5f ? hit.Normal.Normal : Vector3.Up;
		FinishImpact( round, hit, round.Visual.WorldPosition + surfaceNormal * 1.6f );
		return true;
	}

	internal void FinishImpact( SatelliteRound round, SceneTraceResult hit, Vector3 position )
	{
		if ( !Networking.IsHost ) return;
		if ( round.Call == SatelliteCall.Cloud )
			SpawnCloud( position, round.Profile, round.Player, hit.Hit && !hit.StartedSolid ? hit.Normal : Vector3.Up, round.FollowUp );
		else
		{
			var effect = round.MountFx == 8 ? SatelliteFx.TracerImpact : round.Call == SatelliteCall.Artillery ? SatelliteFx.ShellImpact :
				round.Call == SatelliteCall.Rockets ? SatelliteFx.RocketImpact : SatelliteFx.BombImpact;
			var normal = hit.Hit && !hit.StartedSolid ? hit.Normal : Vector3.Up;
			// Only the authoritative sweep can confirm a contact. Keep near misses on the falloff curve.
			if ( round.MountFx == 0 && !round.DirectHull.IsValid() && hit.Hit && !hit.StartedSolid )
			{
				string payload = round.Call == SatelliteCall.Artillery ? "st_shell_direct" :
					round.Call == SatelliteCall.Rockets ? "st_rocket_direct" : "st_bomb_direct";
				round.DirectHull = MountVehicleHit( hit.GameObject, hit.EndPosition, position, round.Player, round.Visual, 3, payload );
			}
			var fullVolume = round.Call != SatelliteCall.Bombing || round.SequenceIndex % 3 == 0;
			var freeBurst = round.MountFx > 0 && (normal.z < .48f || (hit.GameObject.IsValid() &&
				(hit.GameObject.GetComponentInParent<AircraftDamageSystem>().IsValid() || hit.GameObject.GetComponentInParent<FourWheelVehicle>().IsValid())));
			if ( SpawnImpactPresentation( position, effect, round.Profile.ImpactSize * round.VisualScale, normal, fullVolume, round.MountFx, freeBurst, round.FollowUp ) || round.DirectHull.IsValid() )
			{
				var damage = new DamageInfo( round.Profile.Damage, round.Player, round.Visual ) { Position = position, Origin = position };
				damage.Tags.Add( "explosion" );
				if ( round.MountFx == 0 ) damage.Tags.Add( round.Call == SatelliteCall.Artillery ? "st_shell_splash" : "st_air_splash" );
				RadiusDamage.ApplyDamage( new Sphere( position, round.Profile.Radius ), damage, round.Profile.Force, round.DirectHull ?? round.Visual, true );
			}
			else
			{
				Explosion.Spawn( new ExplosionEvent
				{
					Source = round.Visual, Attacker = round.Player, Position = position, Rotation = Rotation.Identity,
					Radius = round.Profile.Radius, Damage = round.Profile.Damage, ForceScale = round.Profile.Force
				} );
			}
			try
			{
				SpawnImpactScar( hit, effect, round.VisualScale );
			}
			catch ( Exception exception )
			{
				Log.Warning( $"Satellite support could not place the impact scar: {exception.Message}" );
			}
		}

		round.Visual.Destroy();
	}

	internal static float ImpactScarWidth( SatelliteFx effect )
	{
		return effect == SatelliteFx.BombImpact ? 292f : effect == SatelliteFx.RocketImpact ? 188f : 153f;
	}

	internal static Rotation ImpactScarRotation( Vector3 normal, float turn )
	{
		var up = normal.z * normal.z > 0.85f ? Vector3.Forward : Vector3.Up;
		return Rotation.LookAt( -normal, up ) * Rotation.FromRoll( turn );
	}

	private void SpawnImpactScar( SceneTraceResult hit, SatelliteFx effect, float scale )
	{
		if ( !hit.Hit || hit.StartedSolid || hit.Normal.LengthSquared < 0.5f ) return;
		var tags = hit.Tags;
		if ( tags is not null )
		{
			foreach ( var tag in tags )
				if ( tag is "player" or "npc" or "ragdoll" or "sky" ) return;
		}
		if ( hit.Body.IsValid() && (int)hit.Body.BodyType != StaticPhysicsBody ) return;
		var normalized = hit.Normal.Normal;
		var width = ImpactScarWidth( effect ) * scale;
		for ( var i = 0; i < ScarSlots; i++ )
		{
			var previous = _scars[i];
			if ( !previous.IsValid() || (previous.WorldPosition - hit.EndPosition).LengthSquared > 1156f ||
				Vector3.Dot( previous.WorldRotation.Forward, -normalized ) < 0.95f ) continue;
			var projection = previous.GetComponent<Decal>( true );
			if ( projection.IsValid() && projection.Size.x >= width * 0.88f ) return;
		}

		var position = hit.EndPosition + normalized * 1.6f;
		var turn = position.x * 0.37f + position.y * 0.23f;
		var pose = new Transform( position, ImpactScarRotation( normalized, turn ) );
		var scar = GameObject.Clone( "effects/satellite_impact_scar.prefab", pose, null, false, "Blast crater" );
		if ( !scar.IsValid() ) return;
		var decal = scar.GetComponent<Decal>( true );
		if ( !decal.IsValid() )
		{
			scar.Destroy();
			return;
		}
		decal.Size = new Vector2( width, width * (0.86f + Rotation.FromYaw( turn ).Forward.y * 0.14f) );
		scar.Flags |= GameObjectFlags.NotSaved;
		scar.Enabled = true;
		scar.NetworkSpawn( true, null );
		_scars[_scarCursor]?.Destroy();
		_scars[_scarCursor] = scar;
		_scarCursor = (_scarCursor + 1) % ScarSlots;
	}

	private void SpawnLaunchReport( SatelliteRound round, string audio = null, Vector3 direction = default )
	{
		var effect = round.Call switch
		{
			SatelliteCall.Artillery => SatelliteFx.ShellLaunch,
			SatelliteCall.Rockets => SatelliteFx.RocketLaunch,
			SatelliteCall.Cloud => SatelliteFx.CanisterLaunch,
			_ => SatelliteFx.Shell
		};
		if ( effect == SatelliteFx.Shell ) return;
		var go = CreatePresentation( "Support launch report", round.LaunchOrigin, effect, 1.8f, 0f );
		if ( !go.IsValid() ) return;
		if ( go.GetComponent<SatelliteStrikePresentation>( true ) is { } fx )
		{
			fx.SupportFollowUp = round.FollowUp;
			fx.AudioOverride = audio;
			fx.MountFx = round.MountFx;
			if ( direction.LengthSquared > .1f ) go.WorldRotation = Rotation.LookAt( direction );
		}
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	private bool SpawnImpactPresentation( Vector3 position, SatelliteFx effect, float size, Vector3 normal, bool fullVolume = true, int signature = 0, bool freeBurst = false, bool followUp = false )
	{
		var look = SatelliteBlastLook.For( effect );
		var burst = CreatePresentation( "Support impact", position, effect, signature == 8 ? 1.52f : effect == SatelliteFx.ShellImpact && !freeBurst ? 3f : look.Duration, size );
		if ( !burst.IsValid() ) return false;
		var presentation = burst.GetComponent<SatelliteStrikePresentation>( true );
		presentation.SurfaceNormal = normal.LengthSquared > 0.01f ? normal.Normal : Vector3.Up;
		presentation.FullVolume = fullVolume;
		presentation.SupportFollowUp = followUp;
		presentation.MountFx = signature;
		presentation.AirBurst = freeBurst;
		presentation.BulletDust = signature == 1 || signature == 6;
		burst.Enabled = true;
		burst.NetworkSpawn( true, null );
		return true;
	}

	private GameObject CreateProjectile( SatelliteRound round, Vector3 trajectory = default )
	{
		var effect = round.Call == SatelliteCall.Artillery ? SatelliteFx.Shell :
			round.Call == SatelliteCall.Rockets ? SatelliteFx.Rocket :
			round.Call == SatelliteCall.Bombing ? SatelliteFx.Bomb :
			SatelliteFx.Canister;
		var go = NewVisual( "Support projectile", round.Start, effect, round.FlightTime, round.BurstLead ? 1f : 0f );
		// A delayed fixed update can create the visual partway into its scheduled flight.
		// Give the local and replicated whistle the same clock as PositionAt and the impact.
		var presentation = go.GetComponent<SatelliteStrikePresentation>( true );
		var manual = trajectory.LengthSquared > .01f;
		if ( presentation.IsValid() )
		{
			presentation.StartedAt = Time.Now - ((float)round.Age - round.FlightStartsAt);
			presentation.SupportFollowUp = round.FollowUp;
			presentation.ContactSeconds = round.ContactSeconds;
			presentation.ImmediateFlightAudio = manual && round.Call == SatelliteCall.Rockets;
			presentation.SilentAudio = round.MountFx == 8;
			presentation.MountFx = round.MountFx;
			presentation.BombReleaseAudio = manual && round.Call == SatelliteCall.Bombing;
		}
		go.WorldRotation = Rotation.LookAt( (manual ? trajectory : round.PositionAt( 0.025f ) - round.Start).Normal );
		var mine = round.MountFx == 3 || round.MountFx == 5;
		var modelPath = mine ? "models/satellite_support/ground/light_mortar/round.vmdl" : SatelliteMunition.ModelPath( round.Call );
		var asset = round.VisualKit;
		var customModel = asset.IsValid() && asset.ProjectileModel.IsValid() && !asset.ProjectileModel.IsError;
		var model = customModel ? asset.ProjectileModel : Model.Load( modelPath );
		var imported = model.IsValid() && !model.IsError;
		if ( !imported ) model = Model.Load( "weapons/ammo/missile/missile.vmdl" );
		if ( !model.IsValid() || model.IsError ) model = Model.Load( "models/dev/sphere.vmdl" );
		var size = round.Call == SatelliteCall.Bombing ? 32f : round.Call == SatelliteCall.Artillery ? 20f : 44f;
		var tint = round.Call == SatelliteCall.Cloud ? new Color( 0.68f, 0.72f, 0.48f ) : manual && round.Call == SatelliteCall.Artillery ? new Color( .23f, .25f, .14f ) : Color.White;
		if ( customModel && float.IsFinite( asset.ProjectileLength ) && asset.ProjectileLength > 0f ) size = MathX.Clamp( asset.ProjectileLength, 4f, 128f );
		AddProjectileModel( go, model, mine ? (round.MountFx == 5 ? 11.7f : 10.4f) : size * round.VisualScale, mine ? Color.White : tint, true );
		go.Transform.ClearInterpolation();
		go.Enabled = true;
		go.NetworkSpawn( true, null );
		return go;
	}

	private static void AddProjectileModel( GameObject parent, Model model, float length, Color tint, bool visible )
	{
		if ( !model.IsValid() || model.IsError ) return;
		var bounds = model.Bounds;
		var size = bounds.Size;
		var extent = size.x > size.y ? size.x : size.y;
		if ( size.z > extent ) extent = size.z;
		if ( extent <= 0f ) return;
		var facing = size.z >= extent ? Rotation.FromPitch( 90f ) :
			size.y >= extent ? Rotation.FromYaw( -90f ) : Rotation.Identity;
		var part = new GameObject( parent, true, "Projectile model" );
		var scale = length / extent;
		part.LocalRotation = facing;
		part.LocalPosition = facing * (-bounds.Center * scale);
		part.LocalScale = Vector3.One * scale;
		var renderer = part.Components.Create<ModelRenderer>( true );
		renderer.Model = model;
		renderer.Tint = tint;
		renderer.Enabled = visible;
	}

	private SatelliteFlyover AddFlyover( Vector3 center, Vector3 heading, Vector3 across, SatelliteAttackProfile profile, bool helicopter, SatelliteVisualKit kit )
	{
		var map = Scene.Get<SatelliteMapSystem>();
		// Prefer a complete run. On small maps try shorter legs, keeping release timing intact.
		for ( var attempt = 0; attempt < 20; attempt++ )
		{
			var course = Rotation.FromYaw( attempt * 137.5f ) * heading;
			var width = Rotation.FromYaw( attempt * 137.5f ) * across;
			var scale = attempt < 5 ? 1f : attempt < 10 ? .62f : attempt < 15 ? .32f : .14f;
			var pass = PlanRun( map, center, course, width, scale, profile, helicopter, kit );
			if ( pass is null ) continue;
			_flyovers[_flyoverCount++] = pass;
			return pass;
		}
		return null;
	}

	private SatelliteFlyover PlanRun( SatelliteMapSystem map, Vector3 center, Vector3 heading, Vector3 across, float scale,
		SatelliteAttackProfile profile, bool helicopter, SatelliteVisualKit kit )
	{
		var highPoint = center;
		for ( var sample = -11; sample <= 6; sample++ )
		{
			var point = center + (heading * (sample * 650f) + across * (helicopter ? 330f : 0f)) * scale;
			if ( !map.WithinMap( point, 64f ) ) return null;
			var roof = Scene.Trace.Ray( map.BelowSky( point + Vector3.Up * 7200f, Vector3.Down ), point + Vector3.Down * 24f )
				.IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( roof.Hit && !roof.StartedSolid && roof.Normal.z > 0.1f && roof.EndPosition.z > highPoint.z )
				highPoint = highPoint.WithZ( roof.EndPosition.z );
		}
		var pass = SatelliteFlyover.CreatePath( highPoint, heading, across, profile, helicopter );
		pass.Start = Vector3.Lerp( highPoint, pass.Start, scale ).WithZ( pass.Start.z );
		pass.End = Vector3.Lerp( highPoint, pass.End, scale ).WithZ( pass.End.z );
		pass.Arc *= scale;
		// Keep the level run and both climb arcs inside the playable volume.
		var ceiling = map.LimitAltitude( pass.End.z + pass.Climb, 200f );
		if ( ceiling < pass.End.z )
		{
			pass.Start -= Vector3.Up * (pass.End.z - ceiling);
			pass.End = pass.End.WithZ( ceiling );
			if ( pass.Start.z < highPoint.z + 240f ) return null;
		}
		if ( pass.End.z + pass.Climb > ceiling ) pass.Climb = ceiling - pass.End.z;
		pass.VisualKit = kit;
		if ( kit.IsValid() ) pass.BayOffset = kit.ResolveBayOffset( pass.BayOffset );
		if ( !helicopter )
		{
			var gravity = Scene.PhysicsWorld.Gravity.z < -1f ? Scene.PhysicsWorld.Gravity.z : -850f;
			var mid = (pass.FirstRelease + pass.LastRelease) * 0.5f;
			var bay = pass.BayAt( mid, 0f );
			var velocity = pass.DropVelocityAt( mid, 0f );
			var drop = SatelliteRound.DropTimeToHeight( bay.z - center.z, velocity.z, gravity );
			// Place the pass around the midpoint of the drop train, not each bomb around the mark.
			var correction = (center - bay).WithZ( 0f ) - velocity.WithZ( 0f ) * SatelliteRound.DropAdvance( drop );
			pass.Start += correction;
			pass.End += correction;
		}
		// Reject obstructed release corridors before accepting the call or spending cooldown.
		var prev = pass.PositionAt( pass.FirstRelease );
		for ( var j = 0; j <= 12; j++ )
		{
			var pos = pass.PositionAt( pass.FirstRelease + (pass.LastRelease - pass.FirstRelease) * (j / 12f) );
			if ( !map.WithinMap( pos, 160f ) ) return null;
			var check = Scene.Trace.Sphere( 144f, prev, pos ).IgnoreDynamic().WithoutTags( "sky", "trigger", "satellite_fx" ).Run();
			if ( check.StartedSolid || check.Hit ) return null;
			prev = pos;
		}
		return pass;
	}

	private void SpawnAircraft( SatelliteFlyover pass, float age )
	{
		var helicopter = pass.Helicopter;
		var aircraft = NewVisual( helicopter ? "Support helicopter" : "Support bomber", pass.PositionAt( age ),
			helicopter ? SatelliteFx.Helicopter : SatelliteFx.Bomber, pass.Duration, 0f );
		pass.Visual = aircraft;
		pass.Spawned = true;
		var presentation = aircraft.GetComponent<SatelliteStrikePresentation>( true );
		if ( presentation.IsValid() ) presentation.StartedAt = Time.Now - age;
		var kit = pass.VisualKit;
		if ( kit.IsValid() && kit.AircraftVisual.IsValid() )
		{
			using ( Scene.Push() )
			{
				var custom = GameObject.Clone( kit.AircraftVisual, aircraft.WorldTransform, aircraft, false, "Custom aircraft visual" );
				if ( custom.IsValid() )
				{
					custom.LocalPosition = Vector3.Zero;
					custom.LocalRotation = Rotation.Identity;
					custom.Enabled = true;
					LaunchAircraftVisual( pass, age );
					return;
				}
			}
		}
		var aircraftModel = Model.Load( helicopter ? "models/satellite_support/helicopter/helicopter.vmdl" :
			"models/satellite_support/bomber/bomber.vmdl" );
		var flightBody = helicopter ? null : Model.Load( "models/satellite_support/bomber/flight_body.vmdl" );
		var leftDoor = helicopter ? null : Model.Load( "models/satellite_support/bomber/bay_left.vmdl" );
		var rightDoor = helicopter ? null : Model.Load( "models/satellite_support/bomber/bay_right.vmdl" );
		var aftProp = helicopter ? null : Model.Load( "models/satellite_support/bomber/prop_aft.vmdl" );
		var frontProp = helicopter ? null : Model.Load( "models/satellite_support/bomber/prop_front.vmdl" );
		var splitBomber = flightBody.IsValid() && !flightBody.IsError && leftDoor.IsValid() && !leftDoor.IsError &&
			rightDoor.IsValid() && !rightDoor.IsError && aftProp.IsValid() && !aftProp.IsError && frontProp.IsValid() && !frontProp.IsError;
		var frameModel = helicopter ? Model.Load( "models/satellite_support/helicopter/airframe.vmdl" ) : null;
		var mainModel = helicopter ? Model.Load( "models/satellite_support/helicopter/main_rotor.vmdl" ) : null;
		var tailModel = helicopter ? Model.Load( "models/satellite_support/helicopter/tail_rotor.vmdl" ) : null;
		var splitRotors = frameModel.IsValid() && !frameModel.IsError && mainModel.IsValid() && !mainModel.IsError &&
			tailModel.IsValid() && !tailModel.IsError;
		if ( splitRotors ) aircraftModel = frameModel;
		if ( splitBomber ) aircraftModel = flightBody;
		if ( aircraftModel.IsValid() && !aircraftModel.IsError )
		{
			var visual = new GameObject( aircraft, true, "Aircraft model" );
			var renderer = visual.Components.Create<ModelRenderer>( true );
			renderer.Model = aircraftModel;
			var bounds = aircraftModel.Bounds;
			var importedHelicopterObj = helicopter && splitRotors;
			// ModelDoc maps OBJ (x, y, z) onto engine (z, x, y).
			// The split Hind has an engine +Y nose and +X roof. The Tu has +X and +Z.
			visual.LocalRotation = SatelliteFlyover.AirframeAlignment( importedHelicopterObj );
			var extent = helicopter && !importedHelicopterObj && bounds.Size.x > bounds.Size.y ? bounds.Size.x : bounds.Size.y;
			if ( extent > 0f )
			{
				var scale = (helicopter ? 400f : 710f) / extent;
				visual.LocalScale = Vector3.One * scale;
				visual.LocalPosition = visual.LocalRotation * (-bounds.Center * scale);
				if ( splitRotors )
				{
					pass.Rotor = AddAircraftPart( visual, mainModel, new Vector3( 21.602f, 30.317f, -0.005f ), "Main rotor" );
					pass.MainAxis = Vector3.Forward;
					pass.TailRotor = AddAircraftPart( visual, tailModel, new Vector3( 17.328f, -110.517f, 9.558f ), "Tail rotor" );
				}
				if ( splitBomber ) AddBomberParts( pass, visual, leftDoor, rightDoor, aftProp, frontProp );
			}
		}
		else
		{
			var fuselage = new Color( 0.19f, 0.25f, 0.26f );
			AddShape( aircraft, Vector3.Zero, new Vector3( 135, 48, 42 ), fuselage );
			AddShape( aircraft, new Vector3( 42, 0, 12 ), new Vector3( 48, 43, 24 ), new Color( 0.38f, 0.69f, 0.76f ) );
			if ( helicopter )
			{
				AddShape( aircraft, new Vector3( -104, 0, 2 ), new Vector3( 138, 16, 14 ), fuselage );
				AddShape( aircraft, new Vector3( -156, 0, 14 ), new Vector3( 26, 10, 42 ), fuselage );
				pass.Rotor = new GameObject( aircraft, true, "Rotor" );
				pass.Rotor.LocalPosition = Vector3.Up * 36;
				AddShape( pass.Rotor, Vector3.Zero, new Vector3( 240, 9, 3 ), fuselage );
				AddShape( pass.Rotor, Vector3.Zero, new Vector3( 9, 240, 3 ), fuselage );
				AddShape( aircraft, new Vector3( 0, 25, -26 ), new Vector3( 113, 8, 8 ), fuselage );
				AddShape( aircraft, new Vector3( 0, -25, -26 ), new Vector3( 113, 8, 8 ), fuselage );
			}
			else
			{
				AddShape( aircraft, new Vector3( -12, 0, -3 ), new Vector3( 62, 240, 9 ), fuselage );
				AddShape( aircraft, new Vector3( -63, 0, 8 ), new Vector3( 25, 93, 6 ), fuselage );
				AddShape( aircraft, new Vector3( -59, 0, 26 ), new Vector3( 26, 8, 48 ), fuselage );
			}
		}
		LaunchAircraftVisual( pass, age );
	}

	private static void LaunchAircraftVisual( SatelliteFlyover pass, float age )
	{
		pass.Visual.WorldRotation = pass.RotationAt( age );
		pass.Visual.Enabled = true;
		pass.Visual.NetworkSpawn( true, null );
	}

	private SatelliteVisualKit FindVisualKit( SatelliteCall call )
	{
		SatelliteVisualKit selected = null;
		foreach ( var kit in Scene.GetAllComponents<SatelliteVisualKit>() )
		{
			if ( !kit.Active || kit.SupportSlot != call || (selected.IsValid() && selected.Priority >= kit.Priority) ) continue;
			selected = kit;
		}
		return selected;
	}

	private static void AddBomberParts( SatelliteFlyover pass, GameObject body, Model leftDoor, Model rightDoor, Model aft, Model front )
	{
		pass.LeftBay = AddAircraftPart( body, leftDoor, new Vector3( 0f, 0.81f, -0.55f ), "Left bomb bay door" );
		pass.RightBay = AddAircraftPart( body, rightDoor, new Vector3( 0f, -0.81f, -0.55f ), "Right bomb bay door" );
		pass.Propellers = new GameObject[PropellerCount];
		for ( var engine = 0; engine < PropellerCount / 2; engine++ )
		{
			var outer = engine % 2 == 0;
			var lateral = (engine < 2 ? 1f : -1f) * (outer ? 12.22f : 6.28f);
			var height = outer ? 0.087f : -0.087f;
			var station = outer ? 5.57f : 9.29f;
			pass.Propellers[engine * 2] = AddAircraftPart( body, aft, new Vector3( station, lateral, height ), "Aft propeller" );
			pass.Propellers[engine * 2 + 1] = AddAircraftPart( body, front, new Vector3( station + 0.75f, lateral, height ), "Front propeller" );
		}
	}

	private static GameObject AddAircraftPart( GameObject parent, Model model, Vector3 pivot, string name )
	{
		var part = new GameObject( parent, true, name );
		part.LocalPosition = pivot;
		part.Components.Create<ModelRenderer>( true ).Model = model;
		return part;
	}

	private void SpawnCloud( Vector3 position, SatelliteAttackProfile profile, GameObject player, Vector3 normal, bool followUp )
	{
		if ( _cloudCount >= EffectSlots ) return;
		var root = NewVisual( "Support cloud", position, SatelliteFx.Cloud, profile.Linger, profile.Radius );
		var effect = root.GetComponent<SatelliteStrikePresentation>( true );
		if ( effect.IsValid() )
		{
			effect.SurfaceNormal = normal;
			effect.SupportFollowUp = followUp;
		}
		root.Enabled = true;
		root.NetworkSpawn( true, null );
		_clouds[_cloudCount++] = new SatelliteCloud { Visual = root, Profile = profile, Player = player };
		EnsureClock();
	}

	private void DamageCloud( SatelliteCloud cloud )
	{
		var radius = cloud.Profile.Radius * SatelliteCloud.Coverage( (float)cloud.Age, cloud.Profile.Linger );
		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			if ( player.IsValid() && player.Enabled && player.Health > 0f )
				DamageInCloud( cloud, player, player.GameObject, radius );
		}
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc.IsValid() && npc.Enabled && npc.Health > 0f && npc is Component.IDamageable target )
				DamageInCloud( cloud, target, npc.GameObject, radius );
	}

	private void DamageInCloud( SatelliteCloud cloud, Component.IDamageable target, GameObject actor, float radius )
	{
		var origin = cloud.Visual.WorldPosition + Vector3.Up * 18f;
		var point = actor.WorldPosition + Vector3.Up * 22f;
		var delta = point - origin;
		if ( delta.WithZ( delta.z * 1.8f ).LengthSquared > radius * radius ) return;
		var trace = Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( actor )
			.WithoutTags( "player", "npc", "ragdoll", "trigger", "satellite_fx" ).Run();
		if ( trace.Hit || trace.StartedSolid ) return;
		foreach ( var mask in actor.GetComponentsInChildren<SatelliteRespirator>( true ) )
			if ( mask.IsSealed ) return;
		var attacker = cloud.Player.IsValid() ? cloud.Player : cloud.Visual;
		var damage = new DamageInfo( cloud.Profile.Damage, attacker, cloud.Visual ) { Position = point, Origin = origin };
		target.OnDamage( damage );
	}

	private GameObject CreatePresentation( string name, Vector3 position, SatelliteFx effect, float duration, float size )
	{
		GameObject visual = null;
		try
		{
			using ( Scene.Push() )
			{
				visual = GameObject.Clone( "effects/satellite_strike_presentation.prefab", new Transform( position ), null, false, name );
				var presentation = visual?.GetComponent<SatelliteStrikePresentation>( true );
				if ( presentation.IsValid() )
				{
					visual.Flags |= GameObjectFlags.NotSaved;
					presentation.Effect = (int)effect;
					presentation.Duration = duration;
					presentation.Size = size;
					presentation.StartedAt = Time.Now;
					// Independent sequence: adding a visual must not consume gameplay RNG.
					_visualSequence = ( _visualSequence * 25173 + 13849 ) % 65536;
					presentation.VisualSeed = 1 + _visualSequence;
					return visual;
				}
			}
		}
		catch ( Exception exception )
		{
			Log.Warning( $"Satellite support could not create the presentation for {effect}: {exception.Message}" );
		}
		visual?.Destroy();
		return null;
	}

	private GameObject NewVisual( string name, Vector3 position, SatelliteFx effect, float duration, float size )
	{
		var visual = CreatePresentation( name, position, effect, duration, size );
		if ( visual.IsValid() ) return visual;
		using ( Scene.Push() )
		{
			var fallback = new GameObject( false, name );
			fallback.Flags |= GameObjectFlags.NotSaved;
			fallback.Tags.Add( "satellite_fx" );
			fallback.WorldPosition = position;
			return fallback;
		}
	}

	private static void AddShape( GameObject parent, Vector3 position, Vector3 size, Color color )
	{
		var go = new GameObject( parent, true, "Airframe" );
		go.LocalPosition = position;
		var renderer = go.Components.Create<ModelRenderer>( true );
		var sphere = Model.Load( "models/dev/sphere.vmdl" );
		renderer.Model = sphere;
		renderer.Tint = color;
		go.LocalScale = size / sphere.Bounds.Size;
	}

	public override void Dispose()
	{
		if ( _clock.IsValid() ) _clock.GameObject.Destroy();
		for ( var i = 0; i < _flyoverCount; i++ ) _flyovers[i].Visual?.Destroy();
		for ( var i = 0; i < _roundCount; i++ ) _rounds[i].Visual?.Destroy();
		for ( var i = 0; i < _cloudCount; i++ ) _clouds[i].Visual?.Destroy();
		for ( var i = 0; i < ScarSlots; i++ ) _scars[i]?.Destroy();
		base.Dispose();
	}
}

public sealed class SatelliteRound
{
	public GameObject DirectHull;
	public float ContactSeconds;
	public int MountFx;
	public SatelliteVisualKit VisualKit;
	public SatelliteFlyover Carrier;
	public Vector3 DropVelocity;
	public float DropGravity;
	public SatelliteCall Call;
	public Vector3 Start;
	public Vector3 End;
	public Vector3 LaunchOrigin;
	public float Delay;
	public bool Reported;
	public float FlightStartsAt;
	public float FlightTime;
	public SatelliteAttackProfile Profile;
	public bool BurstLead;
	public bool FollowUp;
	public float VisualScale = 1f;
	public int SequenceIndex;
	public GameObject Player;
	public TimeSince Age = 0f;
	public GameObject Visual;
	public Vector3 Previous;

	internal static float AirEntryHeight( float targetHeight, float surfaceHeight, float altitude )
	{
		var low = targetHeight + altitude;
		var clear = surfaceHeight + 470f;
		return clear > low ? clear : low;
	}

	internal static float DropAdvance( float seconds ) => seconds / (1f + seconds * 0.052f);

	internal static float DropTimeToHeight( float height, float verticalSpeed, float gravity )
	{
		var fall = -gravity;
		var squared = MathX.Clamp( verticalSpeed * verticalSpeed + 2f * fall * height, 1f, 25000000f );
		var root = 1024f;
		for ( var i = 0; i < 12; i++ ) root = 0.5f * (root + squared / root);
		return MathX.Clamp( (verticalSpeed + root) / fall, 0.04f, 10f );
	}

	internal Vector3 DropPositionAt( float seconds ) => Start + DropVelocity.WithZ( 0f ) * DropAdvance( seconds ) +
		Vector3.Up * (DropVelocity.z * seconds + 0.5f * DropGravity * seconds * seconds);

	internal static float TravelTime( SatelliteCall call, Vector3 start, Vector3 end, float gravityZ, float nominal )
	{
		if ( call == SatelliteCall.Bombing && gravityZ < -1f && start.z > end.z )
		{
			return DropTimeToHeight( start.z - end.z, 0f, gravityZ );
		}
		if ( call is SatelliteCall.Rockets or SatelliteCall.Cloud )
			return MathX.Clamp( (end - start).Length / (call == SatelliteCall.Rockets ? 1900f : 1400f), .45f, 5f );
		return nominal;
	}

	public Vector3 PositionAt( float progress )
	{
		if ( Call is SatelliteCall.Artillery or SatelliteCall.Cloud )
			return Vector3.Lerp( Start, End, progress ) + Vector3.Up * (-.5f * DropGravity * FlightTime * FlightTime * progress * (1f - progress));
		if ( Call == SatelliteCall.Rockets )
		{
			var time = progress * (0.64f + 0.36f * progress);
			var run = End - Start;
			var forward = run.WithZ( 0f );
			var exit = Start + forward * 0.23f + Vector3.Down * 95f;
			var approach = End - forward * 0.23f + Vector3.Up * 530f;
			var a = Vector3.Lerp( Start, exit, time );
			var b = Vector3.Lerp( exit, approach, time );
			var c = Vector3.Lerp( approach, End, time );
			return Vector3.Lerp( Vector3.Lerp( a, b, time ), Vector3.Lerp( b, c, time ), time );
		}
		if ( Call == SatelliteCall.Bombing )
		{
			return DropPositionAt( FlightTime * progress );
		}
		return Vector3.Lerp( Start, End, progress );
	}
}

public sealed class SatelliteFlyover
{
	public SatelliteVisualKit VisualKit;
	public Vector3 BayOffset = new Vector3( 48f, 0f, -76f );
	public GameObject Visual;
	public GameObject Rotor;
	public GameObject TailRotor;
	public GameObject LeftBay;
	public GameObject RightBay;
	public GameObject[] Propellers;
	public Vector3 MainAxis = Vector3.Up;
	public Vector3 Start;
	public Vector3 End;
	public float Duration;
	public float EntryDelay;
	public bool Spawned;
	public Vector3 Arc;
	public float Climb;
	public float FirstRelease;
	public float LastRelease;
	public float LastDoorAngle;
	public bool BayOpenAudioPlayed;
	public bool BayCloseAudioPlayed;
	public bool Helicopter;
	public SatelliteAttackProfile GunProfile;
	public int NextShot;
	public GameObject Attacker;
	public GameObject GunTarget;
	public Vector3 AttackCenter;
	public Vector3 AimPoint;
	public float TrackUntil;
	public float NextSearch;
	public TimeSince Age = 0f;
	public float FlightAge => (float)Age - EntryDelay;

	public static SatelliteFlyover CreatePath( Vector3 ground, Vector3 heading, Vector3 across, SatelliteAttackProfile profile, bool helicopter )
	{
		var approach = helicopter ? 8300f : 12660f;
		var departure = helicopter ? 7100f : 10120f;
		var height = helicopter ? 1260f : 2210f;
		return new SatelliteFlyover
		{
			Start = ground - heading * approach + Vector3.Up * height,
			End = ground + heading * departure + Vector3.Up * (height + (helicopter ? 95f : 40f)),
			Duration = profile.PassTime,
			EntryDelay = profile.EntryDelay,
			Arc = across * (helicopter ? 850f : 132f),
			Climb = helicopter ? 910f : 1870f,
			FirstRelease = profile.FirstShot,
			LastRelease = profile.ShotAt( profile.Rounds - 1 ),
			Helicopter = helicopter
		};
	}

	public static Rotation AirframeAlignment( bool splitHelicopter ) =>
		splitHelicopter ? Rotation.LookAt( Vector3.Left, Vector3.Forward ).Inverse : Rotation.Identity;

	internal static float GunDispersion( int index, bool tracked )
	{
		var spread = (index * 17 % 31) / 30f;
		if ( tracked && index % 4 == 0 ) return 4f + 14f * spread;
		return 43f + spread * 141f;
	}

	public Vector3 MuzzleAt( float time )
	{
		var rotation = RotationAt( time );
		return PositionAt( time ) + rotation.Forward * 172f - rotation.Up * 30f;
	}

	public static float VisibilityAt( float age, float duration )
	{
		var appear = MathX.Clamp( (age / duration - 0.025f) / 0.21f, 0f, 1f );
		var leave = MathX.Clamp( (0.985f - age / duration) / 0.23f, 0f, 1f );
		var visible = appear * leave;
		return visible * visible * (3f - 2f * visible);
	}

	public Vector3 PositionAt( float time )
	{
		var t = MathX.Clamp( time / Duration, 0f, 1f );
		var entryHeight = MathX.Clamp( 1f - t * 2.55f, 0f, 1f );
		var lift = Climb * (entryHeight * entryHeight * 0.8f + t * t * t);
		var sweep = 4f * t * (1f - t);
		if ( Helicopter ) sweep *= Rotation.FromYaw( t * 280f ).Forward.y;
		return Vector3.Lerp( Start, End, t ) + Arc * sweep + Vector3.Up * lift;
	}

	public Vector3 DirectionAt( float time ) => (PositionAt( time + 0.05f ) - PositionAt( time - 0.05f )).Normal;
	internal Vector3 VelocityAt( float time ) => (PositionAt( time + 0.025f ) - PositionAt( time - 0.025f )) * 20f;

	internal Vector3 BayAt( float time, float side )
	{
		var rotation = RotationAt( time );
		return PositionAt( time ) + rotation * BayOffset + rotation.Right * (side * 8f);
	}

	internal Vector3 DropVelocityAt( float time, float side ) => VelocityAt( time ).WithZ( -52f ) + RotationAt( time ).Right.WithZ( 0f ) * (side * 29f);

	public Rotation RotationAt( float time )
	{
		var t = MathX.Clamp( time / Duration, 0f, 1f );
		var ease = t * t * (3f - 2f * t);
		var sway = Rotation.FromYaw( t * 360f ).Forward.y;
		var bank = Helicopter ? -13f * sway + 18f * ease : -6f * sway + 8f * ease;
		return Rotation.LookAt( DirectionAt( time ) ) * Rotation.FromRoll( bank ) *
			Rotation.FromPitch( Helicopter ? 5f - ease * 4f : 0f );
	}

	public float DoorAngleAt( float time )
	{
		var open = MathX.Clamp( (time - FirstRelease + 0.47f) / 0.36f, 0f, 1f );
		var close = MathX.Clamp( (LastRelease + 0.56f - time) / 0.40f, 0f, 1f );
		var travel = open * close;
		return 71f * travel * travel * (3f - 2f * travel);
	}
}

public sealed class SatelliteCloud
{
	public GameObject Visual;
	public SatelliteAttackProfile Profile;
	public GameObject Player;
	public TimeSince Age = 0f;
	public TimeSince SinceTick = 1f;
	public static float Coverage( float age, float duration )
	{
		var growth = MathX.Clamp( age / 2.5f, 0f, 1f );
		var fade = MathX.Clamp( (duration - age) / 3.2f, 0f, 1f );
		return (0.26f + 0.74f * growth * (2f - growth)) * fade;
	}
}

internal sealed class SatelliteGroundBullet
{
	internal GameObject Mount, Shooter, Tracer;
	internal Vector3 Start, Direction;
	internal float Speed, Remaining, Traveled;
	internal bool Twin;
}
