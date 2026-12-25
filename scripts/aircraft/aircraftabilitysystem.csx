using Sandbox;

public enum AircraftAbilityKind { Burst, Projectile, Drop, Field, Recovery }
public enum AircraftWeaponStatus { Ready, Firing, Reloading, Empty, EngineOff, Spooling, WeaponDamaged, Blocked, Busy, Unavailable }

public sealed class AircraftAbilityConfiguration
{
	// Bump when changing For() so aircraft already in Play refresh their cached profiles.
	public const int Revision = 4;
	private const int BurstCapacity = 300;
	public string Name;
	public AircraftAbilityKind Kind;
	public int Capacity;
	public float Cooldown;
	public float Damage;
	public float Radius;
	public float Range = 6500f;
	public float Speed = 2300f;
	public int Volley = 1;
	public float Interval = .12f;
	public float Spread;
	public float Duration = 7f;
	// Zero leaves that presentation channel untouched, including an earlier active emission.
	public float RecoilDistance;
	public float HatchDuration;
	public SatelliteFx Report = SatelliteFx.AircraftCannonReport;
	public SatelliteFx Impact = SatelliteFx.RocketImpact;

	public static AircraftAbilityConfiguration[] For( AircraftKind kind ) => kind switch
	{
		AircraftKind.Ka50 => new[]
		{
			new AircraftAbilityConfiguration { Name = "PULSE CANNON", Kind = AircraftAbilityKind.Burst, Capacity = BurstCapacity, Cooldown = .075f, Damage = 32f, Radius = 16f, RecoilDistance = 5f, HatchDuration = 0f },
			new AircraftAbilityConfiguration { Name = "RIPPLE ROCKETS", Kind = AircraftAbilityKind.Projectile, Capacity = 12, Cooldown = 1.4f, Damage = 78f, Radius = 140f, Volley = 3, Interval = .16f, Spread = 1.7f, Report = SatelliteFx.RocketLaunch, RecoilDistance = 5f, HatchDuration = 0f }
		},
		AircraftKind.Ka27M => new[]
		{
			new AircraftAbilityConfiguration { Name = "CONTAINMENT FIELD", Kind = AircraftAbilityKind.Field, Capacity = 5, Cooldown = 8f, Damage = 12f, Radius = 270f, Duration = 8f, Report = SatelliteFx.CanisterLaunch, RecoilDistance = 0f, HatchDuration = 2.5f },
			new AircraftAbilityConfiguration { Name = "RECOVERY PULSE", Kind = AircraftAbilityKind.Recovery, Capacity = 4, Cooldown = 14f, Damage = .18f, Radius = 500f, Report = SatelliteFx.CanisterLaunch, RecoilDistance = 0f, HatchDuration = 0f }
		},
		AircraftKind.Fighter1 => new[]
		{
			new AircraftAbilityConfiguration { Name = "SKIM BURST", Kind = AircraftAbilityKind.Burst, Capacity = BurstCapacity, Cooldown = .055f, Damage = 13f, Radius = 6f, Range = 4200f, Report = SatelliteFx.AircraftGunReport, RecoilDistance = 5f, HatchDuration = 0f },
			new AircraftAbilityConfiguration { Name = "KINETIC DART", Kind = AircraftAbilityKind.Projectile, Capacity = 8, Cooldown = .7f, Damage = 55f, Radius = 70f, Speed = 3800f, Report = SatelliteFx.RocketLaunch, RecoilDistance = 5f, HatchDuration = 0f }
		},
		AircraftKind.Fighter2 => new[]
		{
			new AircraftAbilityConfiguration { Name = "VECTOR CANNON", Kind = AircraftAbilityKind.Burst, Capacity = BurstCapacity, Cooldown = .08f, Damage = 27f, Radius = 12f, RecoilDistance = 5f, HatchDuration = 0f },
			new AircraftAbilityConfiguration { Name = "TWIN STRIKE", Kind = AircraftAbilityKind.Projectile, Capacity = 8, Cooldown = 1.6f, Damage = 87f, Radius = 150f, Volley = 2, Spread = .7f, Report = SatelliteFx.RocketLaunch, RecoilDistance = 5f, HatchDuration = 0f },
			new AircraftAbilityConfiguration { Name = "AREA CHARGE", Kind = AircraftAbilityKind.Drop, Capacity = 6, Cooldown = 1.2f, Damage = 410f, Radius = 760f * SatelliteAttackProfile.BombScale, Impact = SatelliteFx.BombImpact, Report = SatelliteFx.CanisterLaunch, RecoilDistance = 0f, HatchDuration = 2.5f }
		},
		AircraftKind.Fighter3 => new[]
		{
			new AircraftAbilityConfiguration { Name = "HEAVY SHOCK", Kind = AircraftAbilityKind.Projectile, Capacity = 6, Cooldown = 3.8f, Damage = 235f, Radius = 320f, Speed = 1500f, Impact = SatelliteFx.ShellImpact, Report = SatelliteFx.RocketLaunch, RecoilDistance = 5f, HatchDuration = 0f },
			new AircraftAbilityConfiguration { Name = "SCATTER VOLLEY", Kind = AircraftAbilityKind.Projectile, Capacity = 4, Cooldown = 4.5f, Damage = 58f, Radius = 110f, Volley = 5, Interval = .07f, Spread = 3.8f, Report = SatelliteFx.RocketLaunch, RecoilDistance = 5f, HatchDuration = 0f }
		},
		_ => new[]
		{
			new AircraftAbilityConfiguration { Name = "CARPET PATTERN", Kind = AircraftAbilityKind.Drop, Capacity = 4, Cooldown = 7f, Damage = 490f, Radius = 960f * SatelliteAttackProfile.BombScale, Volley = 6, Interval = .3f, Impact = SatelliteFx.BombImpact, Report = SatelliteFx.CanisterLaunch, RecoilDistance = 0f, HatchDuration = 2.5f },
			new AircraftAbilityConfiguration { Name = "SUPPRESSION GRID", Kind = AircraftAbilityKind.Field, Capacity = 3, Cooldown = 11f, Damage = 18f, Radius = 430f, Duration = 12f, Volley = 3, Interval = .5f, Report = SatelliteFx.CanisterLaunch, RecoilDistance = 0f, HatchDuration = 2.5f }
		}
	};
}

public sealed class AircraftAbilitySystem : Component
{
	[Sync( SyncFlags.FromHost )] public float JammedUntil { get; set; }
	private const int MaxFieldSlots = 12;
	[Property] public string Package { get; set; }
	[Sync( SyncFlags.FromHost )] public Vector2 SightDrive { get; set; }
	[Property] public string LoadoutProfile { get; set; }
	private string SelectedProfile => string.IsNullOrWhiteSpace( LoadoutProfile ) ? Package : LoadoutProfile;
	internal bool UtilityLoadout => SelectedProfile is "utility" or "blackhawk";
	internal bool AttackLoadout => SelectedProfile is "attack" or "apache";
	public bool Unarmed => SelectedProfile == "transport";
	private AircraftAbilityConfiguration[] Profiles()
	{
		if ( Unarmed ) return new AircraftAbilityConfiguration[0];
		if ( UtilityLoadout ) return new[]
		{
			new AircraftAbilityConfiguration { Name = "PAIR DROP", Kind = AircraftAbilityKind.Drop, Capacity = 3, Cooldown = 4.5f, Damage = 560f, Radius = 980f * SatelliteAttackProfile.BombScale, Volley = 2, Interval = .33f, Impact = SatelliteFx.BombImpact },
			new AircraftAbilityConfiguration { Name = "SUPPORT MG", Kind = AircraftAbilityKind.Burst, Capacity = 480, Cooldown = .067f, Damage = 16f, Range = 5350f, Radius = 8f, Report = SatelliteFx.AircraftGunReport }
		};
		if ( AttackLoadout ) return new[]
		{
			new AircraftAbilityConfiguration { Name = "CHAIN GUN", Kind = AircraftAbilityKind.Burst, Capacity = 240, Cooldown = .105f, Damage = 43f, Range = 8150f, Radius = 19f, RecoilDistance = 3f },
			new AircraftAbilityConfiguration { Name = "POD SALVO", Kind = AircraftAbilityKind.Projectile, Capacity = 8, Cooldown = 2.45f, Damage = 61f, Radius = 112f, Volley = 4, Interval = .11f, Spread = 1.15f, Speed = 2950f, Report = SatelliteFx.RocketLaunch },
			new AircraftAbilityConfiguration { Name = "HEAVY AT", Kind = AircraftAbilityKind.Projectile, Capacity = 4, Cooldown = 3.8f, Damage = 315f, Radius = 180f, Speed = 3900f, Report = SatelliteFx.RocketLaunch }
		};
		return AircraftAbilityConfiguration.For( Craft.Kind );
	}
	[Property] public GameObject Origin { get; set; }
	[Property] public Vector3 LauncherOffset { get; set; }
	[Property] public GameObject DropOrigin { get; set; }
	[Sync( SyncFlags.FromHost )] public int Selected { get; set; }
	[Sync( SyncFlags.FromHost )] public int Ammo { get; set; }
	[Sync( SyncFlags.FromHost )] public int LastChargedSlot { get; set; }
	[Sync( SyncFlags.FromHost )] public float ReadyAt { get; set; }
	[Sync( SyncFlags.FromHost )] public int ShotSequence { get; set; }
	[Sync( SyncFlags.FromHost )] public float LastAbilityAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float LastRecoilAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float RecoilDistance { get; set; }
	[Sync( SyncFlags.FromHost )] public float LastHatchAt { get; set; }
	[Sync( SyncFlags.FromHost )] public float HatchDuration { get; set; }
	[Sync( SyncFlags.FromHost )] public int RejectionSequence { get; set; }
	[Sync( SyncFlags.FromHost )] public AircraftWeaponStatus WeaponStatus { get; set; }
	[Sync( SyncFlags.FromHost )] public int PendingRounds { get; set; }
	[Sync( SyncFlags.FromHost )] public string ActiveVolleyName { get; set; }
	[Sync( SyncFlags.FromHost )] public int BurstReportSequence { get; set; }
	[Sync( SyncFlags.FromHost )] public float LastBurstReportAt { get; set; }
	public string SelectedName => Current?.Name ?? "";
	public AircraftAbilityKind SelectedKind => Current?.Kind ?? AircraftAbilityKind.Recovery;
	public int SelectedCapacity => Current?.Capacity ?? 0;
	public bool OtherVolley => !string.IsNullOrEmpty( ActiveVolleyName ) &&
		!string.Equals( ActiveVolleyName, SelectedName, System.StringComparison.Ordinal );
	public float ReloadRemaining => MathX.Clamp( ReadyAt - Time.Now, 0f, 60f );
	private GameObject Operator
	{
		get
		{
			if ( Craft.IsOpponent ) return GameObject;
			var pilot = Craft.Pilot;
			return pilot.IsValid() && pilot.Health > 0f ? pilot.GameObject : null;
		}
	}
	internal float Reach => Current?.Range ?? 0f;
	internal float ProjectileSpeed => Current?.Speed ?? 0f;
	internal void PickOpponentWeapon( AircraftAbilityKind preferred )
	{
		if ( !Networking.IsHost || IsProxy || !Craft.IsValid() || !Craft.IsOpponent || Unarmed || _remaining > 0 ) return;
		InitializeStores();
		int available = -1;
		for ( int i = 0; i < _stores.Length; i++ )
		{
			var kind = Loadout[i].Kind;
			if ( _stores[i] <= 0 || kind == AircraftAbilityKind.Recovery ) continue;
			if ( available < 0 || i == Selected ) available = i;
			if ( kind == preferred ) { available = i; break; }
		}
		if ( available < 0 || available == Selected ) return;
		Selected = available;
		Ammo = _stores[Selected];
		_statusHold = 0f;
		UpdateWeaponStatus();
	}
	internal Vector3 BotAim { get; set; }
	internal Vector3 BotMuzzle => LaunchPoint( Current, SelectedKind == AircraftAbilityKind.Drop || SelectedKind == AircraftAbilityKind.Field );
	public bool Ready => Ammo > 0 && HasStation( Current ) && ReloadRemaining <= 0f && Craft.IsValid() && Craft.EngineOn && Craft.Spool > .7f &&
		Operator.IsValid() && Craft.Damage.IsValid() && Craft.Damage.AbilityEfficiency > .17f && !Craft.Damage.Destroyed && !Craft.Damage.Falling;
	private AircraftController _craft;
	private AircraftController Craft => _craft.IsValid() ? _craft : _craft = GetComponent<AircraftController>();
	// Breen keeps live stores across reloads. Preserve rounds already spent when capacity changes.
	private AircraftAbilityConfiguration[] _loadout;
	private int _profileRevision;
	private AircraftAbilityConfiguration[] Loadout
	{
		get
		{
			if ( _profileRevision != AircraftAbilityConfiguration.Revision || _loadout is null )
			{
				var previous = _loadout;
				_loadout = Profiles();
				if ( Networking.IsHost && !IsProxy && previous is not null && previous.Length != _loadout.Length )
				{
					_stores = null; Selected = 0; _pending = null; _remaining = PendingRounds = 0; ActiveVolleyName = null;
				}
				if ( Networking.IsHost && !IsProxy && previous is not null && _stores is not null )
				{
					for ( var i = 0; i < _loadout.Length && i < previous.Length && i < _stores.Length; i++ )
					{
						var profile = _loadout[i];
						if ( profile.Kind != AircraftAbilityKind.Burst || previous[i].Capacity == profile.Capacity ) continue;
						var spent = previous[i].Capacity - _stores[i];
						_stores[i] = (int)MathX.Clamp( profile.Capacity - spent, 0, profile.Capacity );
						if ( Selected == i ) Ammo = _stores[i];
					}
				}
				_profileRevision = AircraftAbilityConfiguration.Revision;
			}
			return _loadout;
		}
	}
	private int LoadoutCount { get { var count = 0; foreach ( var profile in Loadout ) { count++; } return count; } }
	private AircraftAbilityConfiguration Current { get { var options = Loadout; return Selected >= 0 && Selected < options.Length ? options[Selected] : null; } }
	private int[] _stores;
	private AircraftAbilityConfiguration _pending;
	private GameObject _volleyPilot;
	private int _remaining;
	private int _roundIndex;
	private TimeUntil _roundIn;
	private TimeUntil _statusHold;
	private float _blockedSeconds;
	private AircraftWeaponStatus _lastEmitFailure;
	private bool _triggerHeld;
	private GameObject _feedbackPilot;
	private int _observedSelection;
	private int _observedRejection;
	private int _observedBurstReport;
	private SoundHandle _burstAudio;

	protected override void OnUpdate()
	{
		if ( !Game.IsPlaying || !Craft.IsValid() ) { StopBurstAudio(); return; }
		var pilot = Craft.Pilot;
		if ( !pilot.IsValid() || !pilot.IsLocalPlayer || pilot.Health <= 0f ) _feedbackPilot = null;
		else if ( _feedbackPilot != pilot.GameObject )
		{
			_feedbackPilot = pilot.GameObject;
			_observedSelection = Selected;
			_observedRejection = RejectionSequence;
		}
		else
		{
			if ( _observedSelection != Selected ) SatelliteSpatialAudio.PlayLocal( "ui_mode" );
			if ( _observedRejection != RejectionSequence ) SatelliteSpatialAudio.PlayLocal( "ui_error" );
			_observedSelection = Selected;
			_observedRejection = RejectionSequence;
		}
		// Rotorcraft use a separate short recording per shot. Jets retain their sustained loop.
		if ( _observedBurstReport != BurstReportSequence )
		{
			_observedBurstReport = BurstReportSequence;
			if ( Time.Now - LastBurstReportAt < .18f && (UtilityLoadout || AttackLoadout || Craft.Kind == AircraftKind.Ka50 || Craft.Kind == AircraftKind.Ka27M) )
			{
				var at = Origin.IsValid() ? Origin.WorldPosition : WorldPosition;
				var key = UtilityLoadout ? "heli_hawk" : AttackLoadout ? "heli_apache" : Craft.Kind == AircraftKind.Ka27M ? "crew_auto" : "heli_ka52";
				SatelliteReportMix.Project( SatelliteSpatialAudio.Play( key, at ), at, Scene, false );
			}
			else if ( Time.Now - LastBurstReportAt < .18f && (_burstAudio is null || !_burstAudio.IsPlaying) )
			{
				var muzzle = Origin.IsValid() ? Origin.WorldPosition : WorldPosition;
				_burstAudio = SatelliteSpatialAudio.Play( GunSound( Craft.Kind ), muzzle );
				SatelliteReportMix.Project( _burstAudio, muzzle, Scene, false );
			}
		}
		if ( _burstAudio is null ) return;
		_burstAudio.Position = Origin.IsValid() ? Origin.WorldPosition : WorldPosition;
		if ( Time.Now - LastBurstReportAt >= .18f ) StopBurstAudio();
	}

	private static string GunSound( AircraftKind kind ) => kind switch
	{
		AircraftKind.Fighter1 => "minigun_burst",
		AircraftKind.Fighter2 => "minigun_burst_b",
		AircraftKind.Fighter3 => "su35_burst",
		_ => "cannon_burst"
	};

	private void StopBurstAudio()
	{
		_burstAudio?.Stop( .14f );
		_burstAudio = null;
		_observedBurstReport = BurstReportSequence;
	}

	protected override void OnDisabled() { StopBurstAudio(); _feedbackPilot = null; }
	protected override void OnDestroy() => StopBurstAudio();

	private void InitializeStores()
	{
		if ( _stores is not null && _profileRevision == AircraftAbilityConfiguration.Revision ) return;
		var profiles = Loadout;
		if ( _stores is not null || profiles.Length == 0 ) return;
		_stores = new int[LoadoutCount];
		var index = 0;
		foreach ( var profile in profiles ) { _stores[index] = profile.Capacity; index++; }
		Ammo = _stores[Selected];
	}

	public void SelectNext()
	{
		if ( !Networking.IsHost || IsProxy || !Craft.IsValid() ) return;
		if ( Unarmed ) return;
		InitializeStores();
		Selected = (Selected + 1) % LoadoutCount;
		Ammo = _stores[Selected];
		if ( _remaining <= 0 )
		{
			_statusHold = 0f;
			UpdateWeaponStatus();
		}
	}

	public void Tick( bool trigger, float dt )
	{
		if ( !Networking.IsHost || IsProxy || !Craft.IsValid() ) return;
		if ( !Craft.IsOpponent && (AttackLoadout || UtilityLoadout) )
		{
			var command = new Vector2( Craft.Axes.x * 5.4f, -Craft.Axes.z * 6.8f );
			SightDrive += (command - SightDrive) * MathX.Clamp( dt * 9f, 0f, 1f );
		}
		if ( Unarmed )
		{
			if ( Ammo != 0 || PendingRounds != 0 ) { Ammo = PendingRounds = _remaining = 0; ActiveVolleyName = null; _pending = null; }
			WeaponStatus = AircraftWeaponStatus.Unavailable;
			return;
		}
		InitializeStores();
		if ( Time.Now < JammedUntil )
		{
			_remaining = PendingRounds = 0;
			_pending = null;
			ActiveVolleyName = null;
			_triggerHeld = trigger;
			WeaponStatus = AircraftWeaponStatus.Blocked;
			return;
		}
		var pressed = trigger && !_triggerHeld;
		_triggerHeld = trigger;
		if ( _remaining > 0 )
		{
			if ( _lastEmitFailure != AircraftWeaponStatus.Ready ) _blockedSeconds += MathX.Clamp( dt, 0f, .1f );
			var source = Operator;
			if ( !source.IsValid() || source != _volleyPilot || (Craft.IsOpponent && !trigger) || !Craft.Damage.IsValid() ||
				Craft.Damage.Destroyed || !HasStation( _pending ) || Craft.Damage.AbilityEfficiency <= .17f || !Craft.EngineOn )
			{
				_remaining = 0;
				_pending = null;
				_volleyPilot = null;
				PendingRounds = 0;
				_statusHold = 1.2f;
				WeaponStatus = AircraftWeaponStatus.Unavailable;
			}
			else if ( (float)_roundIn <= 0f )
			{
				if ( Emit( _pending, _roundIndex ) )
				{
					_roundIndex++;
					_remaining--;
					_blockedSeconds = 0f;
					_lastEmitFailure = AircraftWeaponStatus.Ready;
					_roundIn = _remaining > 0 ? _pending.Interval : 0f;
					if ( _remaining == 0 ) { _pending = null; _volleyPilot = null; ActiveVolleyName = null; }
				}
				else
				{
					if ( _blockedSeconds >= 1f )
					{
						_remaining = 0;
						_pending = null;
						_volleyPilot = null;
						PendingRounds = 0;
						// Keep the failed profile attached to its message until the hold ends.
						_statusHold = 1.4f;
						WeaponStatus = _lastEmitFailure;
						RejectionSequence++;
					}
					else
					{
						_roundIn = .08f;
					}
				}
			}
			PendingRounds = _remaining;
			if ( _remaining > 0 ) { UpdateWeaponStatus(); return; }
		}
		UpdateWeaponStatus();
		if ( !trigger || !Ready || _remaining > 0 )
		{
			if ( pressed ) RejectionSequence++;
			UpdateWeaponStatus();
			return;
		}
		var profile = Current;
		ActiveVolleyName = null;
		if ( profile.Kind == AircraftAbilityKind.Field && !CanFitFieldVolley( profile.Volley ) )
		{
			_lastEmitFailure = AircraftWeaponStatus.Busy;
			WeaponStatus = AircraftWeaponStatus.Busy;
			_statusHold = 1.4f;
			if ( pressed ) RejectionSequence++;
			return;
		}
		if ( !Emit( profile, 0 ) )
		{
			if ( pressed ) RejectionSequence++;
			WeaponStatus = _lastEmitFailure;
			_statusHold = 1.4f;
			return;
		}
		Ammo = --_stores[Selected];
		LastChargedSlot = Selected;
		ReadyAt = Time.Now + profile.Cooldown;
		_pending = profile;
		_volleyPilot = Operator;
		_remaining = profile.Volley - 1;
		ActiveVolleyName = _remaining > 0 ? profile.Name : null;
		PendingRounds = _remaining;
		_roundIndex = 1;
		_roundIn = profile.Interval;
		_blockedSeconds = 0f;
		_lastEmitFailure = AircraftWeaponStatus.Ready;
		_statusHold = 0f;
		WeaponStatus = AircraftWeaponStatus.Firing;
	}

	private void UpdateWeaponStatus()
	{
		if ( (float)_statusHold > 0f ) return;
		if ( _remaining > 0 ) { WeaponStatus = _lastEmitFailure == AircraftWeaponStatus.Ready ? AircraftWeaponStatus.Firing : _lastEmitFailure; return; }
		ActiveVolleyName = null;
		if ( !Operator.IsValid() ) WeaponStatus = AircraftWeaponStatus.Unavailable;
		else if ( Ammo <= 0 ) WeaponStatus = AircraftWeaponStatus.Empty;
		else if ( Craft.Damage.AbilityEfficiency <= .17f || !HasStation( Current ) ) WeaponStatus = AircraftWeaponStatus.WeaponDamaged;
		else if ( !Craft.EngineOn ) WeaponStatus = AircraftWeaponStatus.EngineOff;
		else if ( Craft.Spool <= .7f ) WeaponStatus = AircraftWeaponStatus.Spooling;
		else if ( ReloadRemaining > 0f ) WeaponStatus = AircraftWeaponStatus.Reloading;
		else if ( LastAbilityAt > 0f && Time.Now - LastAbilityAt < .16f ) WeaponStatus = AircraftWeaponStatus.Firing;
		else WeaponStatus = AircraftWeaponStatus.Ready;
	}

	private bool HasStation( AircraftAbilityConfiguration profile )
	{
		if ( profile == null || !Craft.IsValid() || !Craft.Damage.IsValid() ) return false;
		bool paired = profile.Kind == AircraftAbilityKind.Projectile ||
			(UtilityLoadout && (profile.Kind == AircraftAbilityKind.Drop || profile.Kind == AircraftAbilityKind.Field));
		return !paired || !Craft.Damage.Detached( 2 ) || !Craft.Damage.Detached( 3 );
	}

	private float StationSide()
	{
		if ( Craft.IsValid() && Craft.Damage.IsValid() )
		{
			if ( Craft.Damage.Detached( 2 ) ) return -1f;
			if ( Craft.Damage.Detached( 3 ) ) return 1f;
		}
		return (ShotSequence & 1) == 0 ? -1f : 1f;
	}

	private Vector3 LaunchPoint( AircraftAbilityConfiguration profile, bool drop )
	{
		var mount = drop ? DropOrigin : Origin;
		var point = mount.IsValid() ? mount.WorldPosition : WorldPosition + WorldRotation * (drop ? new Vector3( 0f, 0f, -22f ) : new Vector3( 110f, 0f, 4f ));
		if ( drop && UtilityLoadout )
			return WorldPosition + WorldRotation * new Vector3( 7f, StationSide() * 83f, -23f );
		if ( profile.Kind == AircraftAbilityKind.Projectile )
		{
			// Alternate the two stations only after a round actually clears its mount.
			float side = StationSide();
			var station = Craft.Kind switch
			{
				AircraftKind.Ka50 => new Vector3( 98f, side * 103f, 25f ),
				AircraftKind.Fighter1 => new Vector3( 16f, side * 140f, -14f ),
				AircraftKind.Fighter2 => new Vector3( 8f, side * 82f, 8f ),
				AircraftKind.Fighter3 => new Vector3( -7f, side * 93f, 16f ),
				_ => Vector3.Zero
			};
			if ( LauncherOffset.LengthSquared > 0f ) station = LauncherOffset.WithY( side * LauncherOffset.y );
			if ( station.LengthSquared > 0f ) point = WorldPosition + WorldRotation * station;
		}
		return point;
	}

	private Vector3 LaunchDirection( AircraftAbilityConfiguration profile, int index, bool drop )
	{
		var rotation = !drop && Origin.IsValid() ? Origin.WorldRotation : WorldRotation;
		if ( Craft.IsOpponent && !drop && BotAim.LengthSquared > .5f )
		{
			// A short, limited gun traverse. The projectile still starts at the real station.
			var line = BotAim.Normal;
			if ( Vector3.Dot( line, rotation.Forward ) > (Craft.Configuration.Rotorcraft ? .83f : .985f) )
				rotation = Rotation.LookAt( line );
		}
		else if ( profile.Kind == AircraftAbilityKind.Burst && (UtilityLoadout || AttackLoadout) )
			rotation = rotation * Rotation.From( SightDrive.x, SightDrive.y, 0f );
		return rotation * Rotation.FromYaw( (index - (profile.Volley - 1) * .5f) * profile.Spread ) * Vector3.Forward;
	}

	private Vector3 LaunchVelocity( AircraftAbilityConfiguration profile, Vector3 direction, bool drop )
	{
		var inherited = Craft.IsProxy || !Craft.Body.IsValid() ? Craft.Velocity : Craft.Body.Velocity;
		return inherited + (drop ? Vector3.Down * 45f : direction * profile.Speed);
	}

	private bool Emit( AircraftAbilityConfiguration profile, int index )
	{
		_lastEmitFailure = AircraftWeaponStatus.Ready;
		var drop = profile.Kind is AircraftAbilityKind.Drop or AircraftAbilityKind.Field;
		var point = LaunchPoint( profile, drop );
		var direction = LaunchDirection( profile, index, drop );
		if ( profile.Kind != AircraftAbilityKind.Recovery )
		{
			var path = Scene.Trace.Sphere( 3f, point, point + (drop ? Vector3.Down : direction) * 10f )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "satellite_fx" );
			if ( !Craft.IsOpponent ) path = path.IgnoreGameObjectHierarchy( Operator );
			var clearance = path.Run();
			if ( clearance.StartedSolid || clearance.Hit ) { _lastEmitFailure = AircraftWeaponStatus.Blocked; return false; }
		}
		if ( profile.Kind == AircraftAbilityKind.Recovery )
		{
			foreach ( var damage in Scene.GetAllComponents<AircraftDamageSystem>() )
				if ( (damage.WorldPosition - WorldPosition).LengthSquared < profile.Radius * profile.Radius ) damage.Repair( profile.Damage );
			AircraftEffects.Present( Scene, WorldPosition, SatelliteFx.ScreenSmoke, 2f, 55f, audioOverride: "recovery_pulse" );
		}
		else if ( profile.Kind == AircraftAbilityKind.Burst ) FireBurst( profile, point, direction );
		else
		{
			var active = 0;
			foreach ( var existing in Scene.GetAllComponents<AircraftAbilityProjectile>() ) { active++; }
			if ( active >= 48 ) { _lastEmitFailure = AircraftWeaponStatus.Busy; return false; }
			var go = new GameObject( false, "Aircraft game projectile" );
			go.Flags |= GameObjectFlags.NotSaved;
			go.WorldPosition = point;
			go.WorldRotation = Rotation.LookAt( drop ? Vector3.Down : direction );
			go.Tags.Add( "satellite_fx" );
			var projectile = go.Components.Create<AircraftAbilityProjectile>();
			projectile.Source = GameObject;
			projectile.AirLaunched = true;
			projectile.Owner = Operator;
			projectile.InitialVelocity = LaunchVelocity( profile, direction, drop );
			projectile.Gravity = drop;
			if ( drop && profile.Kind != AircraftAbilityKind.Field )
				PredictFlight( point, projectile.InitialVelocity, true, projectile );
			projectile.Damage = profile.Damage;
			projectile.Radius = profile.Radius;
			projectile.Field = profile.Kind == AircraftAbilityKind.Field;
			projectile.FieldDuration = profile.Duration;
			projectile.Impact = (int)profile.Impact;
			projectile.FlightAudio = profile.Kind == AircraftAbilityKind.Field ? "canister_flight" : drop ? "bomb_fall" : "rocket_flight";
			projectile.LaunchedAt = Time.Now;
			AddProjectileModel( go, profile );
			if ( !drop && profile.Kind == AircraftAbilityKind.Projectile ) projectile.EnsureExhaustVisual();
			go.Enabled = true;
			go.NetworkSpawn( true, null );
		}
		ShotSequence++;
		LastAbilityAt = Time.Now;
		// Use the emitted profile, including pending volley rounds after selection changes.
		// A disabled channel must not cancel or restart a different ability's active pose.
		if ( profile.RecoilDistance > 0f )
		{
			RecoilDistance = profile.RecoilDistance;
			LastRecoilAt = LastAbilityAt;
		}
		if ( profile.HatchDuration > 0f )
		{
			HatchDuration = profile.HatchDuration;
			LastHatchAt = LastAbilityAt;
		}
		if ( profile.Kind == AircraftAbilityKind.Burst )
		{
			LastBurstReportAt = Time.Now;
			BurstReportSequence++;
		}
		var flashSize = profile.Kind == AircraftAbilityKind.Burst ? 22f : 25f;
		AircraftEffects.Present( Scene, point, profile.Report, .4f, flashSize, direction,
			audioOverride: profile.Kind == AircraftAbilityKind.Drop ? "bomb_release" : null,
			silentAudio: profile.Kind == AircraftAbilityKind.Recovery || profile.Kind == AircraftAbilityKind.Burst );
		return true;
	}

	private bool CanFitFieldVolley( int rounds ) => FieldSlotsInUse( Scene ) + rounds <= MaxFieldSlots;

	internal static int FieldSlotsInUse( Scene scene, GameObject excludedProjectile = null )
	{
		var occupied = 0;
		foreach ( var field in scene.GetAllComponents<AircraftAbilityField>() )
			if ( field.IsValid() && field.GameObject.Enabled ) occupied++;
		foreach ( var projectile in scene.GetAllComponents<AircraftAbilityProjectile>() )
			if ( projectile.IsValid() && projectile.GameObject != excludedProjectile && projectile.GameObject.Enabled && projectile.Field ) occupied++;
		foreach ( var ability in scene.GetAllComponents<AircraftAbilitySystem>() )
			if ( ability.IsValid() && ability._remaining > 0 && ability._pending?.Kind == AircraftAbilityKind.Field ) occupied += ability._remaining;
		return occupied;
	}

	internal void ReportFieldCapacityFailure()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		WeaponStatus = AircraftWeaponStatus.Busy;
		_statusHold = 1.4f;
		RejectionSequence++;
	}

	private static void AddProjectileModel( GameObject root, AircraftAbilityConfiguration profile )
	{
		var path = profile.Kind switch
		{
			AircraftAbilityKind.Drop => "models/satellite_support/ordnance/bomb.vmdl",
			AircraftAbilityKind.Field => "models/satellite_support/field/canister.vmdl",
			_ when profile.Impact == SatelliteFx.ShellImpact => "models/satellite_support/ordnance/shell.vmdl",
			_ => "models/satellite_support/ordnance/rocket.vmdl"
		};
		var model = Model.Load( path );
		if ( !model.IsValid() || model.IsError ) model = Model.Load( "weapons/ammo/missile/missile.vmdl" );
		if ( !model.IsValid() || model.IsError ) return;
		var bounds = model.Bounds;
		var dimensions = bounds.Size;
		var extent = dimensions.x > dimensions.y ? dimensions.x : dimensions.y;
		if ( dimensions.z > extent ) extent = dimensions.z;
		if ( extent <= 0f ) return;
		var length = profile.Kind == AircraftAbilityKind.Drop ? 34f : profile.Impact == SatelliteFx.ShellImpact ? 24f : profile.Kind == AircraftAbilityKind.Field ? 30f : 46f;
		var facing = dimensions.z >= extent ? Rotation.FromPitch( 90f ) : dimensions.y >= extent ? Rotation.FromYaw( -90f ) : Rotation.Identity;
		var part = new GameObject( root, true, "Aircraft projectile body" );
		part.Flags |= GameObjectFlags.NotSaved;
		var scale = length / extent;
		part.LocalRotation = facing;
		part.LocalPosition = facing * ( -bounds.Center * scale );
		part.LocalScale = Vector3.One * scale;
		var renderer = part.Components.Create<ModelRenderer>( true );
		renderer.Model = model;
	}

	// Predict the next round without consuming ammo or advancing the volley.
	private TimeUntil _nextDropSample;
	private Vector3 _dropPoint;
	private int _dropSelection = -1;
	public Vector3 SightPoint()
	{
		if ( Unarmed ) return WorldPosition;
		var profile = Current;
		var drop = profile.Kind is AircraftAbilityKind.Drop or AircraftAbilityKind.Field;
		var index = PendingRounds > 0 && !OtherVolley ? profile.Volley - PendingRounds : 0;
		var start = LaunchPoint( profile, drop );
		var direction = LaunchDirection( profile, index, drop );
		if ( profile.Kind == AircraftAbilityKind.Burst )
		{
			var end = start + direction * profile.Range;
			var hit = TraceBurst( start, end );
			return hit.Hit ? hit.EndPosition : end;
		}
		if ( drop && _dropSelection == Selected && (float)_nextDropSample > 0f ) return _dropPoint;
		var velocity = LaunchVelocity( profile, direction, drop );
		var finish = PredictFlight( start, velocity, drop );
		if ( drop )
		{
			_dropPoint = finish;
			_dropSelection = Selected;
			_nextDropSample = .05f;
		}
		return finish;
	}

	private Vector3 PredictFlight( Vector3 start, Vector3 velocity, bool drop, AircraftAbilityProjectile falling = null )
	{
		var pilot = Craft.Pilot;
		var steps = drop ? 60 : 1;
		var dt = 12f / steps;
		for ( var i = 0; i < steps; i++ )
		{
			var end = start + velocity * dt;
			if ( drop )
			{
				end += Scene.PhysicsWorld.Gravity * (.5f * dt * dt);
				velocity += Scene.PhysicsWorld.Gravity * dt;
			}
			var ray = Scene.Trace.Sphere( 3f, start, end ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "sky", "trigger", "satellite_fx" );
			if ( pilot.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( pilot.GameObject );
			var hit = ray.Run();
			if ( hit.StartedSolid ) return start;
			if ( hit.Hit && falling.IsValid() ) falling.ContactSeconds = (i + hit.Fraction) * dt;
			if ( hit.Hit ) return hit.EndPosition + hit.Normal * 4f;
			start = end;
		}
		return start;
	}

	private SceneTraceResult TraceBurst( Vector3 start, Vector3 end )
	{
		var ray = Scene.Trace.Ray( start, end ).UseHitboxes().IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "satellite_fx" );
		var pilot = Craft.Pilot;
		if ( pilot.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( pilot.GameObject );
		return ray.Run();
	}

	private void FireBurst( AircraftAbilityConfiguration profile, Vector3 point, Vector3 direction )
	{
		var end = point + direction * profile.Range;
		var hit = TraceBurst( point, end );
		var target = hit.Hit ? hit.EndPosition : end;
		AircraftEffects.Present( Scene, point, SatelliteFx.AircraftTracer, .22f, (target - point).Length, direction );
		if ( !hit.Hit ) return;
		AircraftEffects.Present( Scene, hit.EndPosition + hit.Normal * 2f, SatelliteFx.TracerImpact, .56f, 12f, hit.Normal );
		var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( victim is null ) return;
		var damage = new DamageInfo( profile.Damage, Operator, GameObject ) { Origin = point, Position = hit.EndPosition };
		damage.Tags.Add( "bullet" );
		damage.Tags.Add( UtilityLoadout ? "st_air_mg" : "st_air_cannon" );
		victim.OnDamage( damage );
	}
}

public sealed class AircraftAbilityProjectile : Component
{
	// Host-only target. Once the aircraft leaves the seeker's view, coast straight.
	internal GameObject PilaTarget { get; set; }
	// Host-side launch provenance. The handheld launcher shares this projectile class.
	internal bool AirLaunched { get; set; }
	private bool _pila;
	[Property] public GameObject Source { get; set; }
	[Property] public GameObject Owner { get; set; }
	[Property] public Vector3 InitialVelocity { get; set; }
	[Property] public bool Gravity { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public bool Field { get; set; }
	[Property] public float FieldDuration { get; set; }
	[Property] public int Impact { get; set; }
	[Property] public float ContactSeconds { get; set; }
	private bool _heardFall;
	[Property] public string FlightAudio { get; set; }
	[Property] public float LaunchedAt { get; set; }
	public ModelRenderer Exhaust { get; set; }
	private SatelliteSmokeTrail _trail;
	private TimeUntil _trailRetryIn;
	private Vector3 _trailAnchor;
	private Vector3 _velocity;
	private TimeSince _age;
	private SoundHandle _flightAudio;
	protected override void OnStart()
	{
		_velocity = InitialVelocity;
		_pila = PilaTarget.IsValid();
		_age = 0f;
		// These projectiles collide on the host at an unknown time, often within a fraction
		// of a second. Play one initial cue; never schedule against the 12-second safety cap.
		if ( FlightAudio != "bomb_fall" && Time.Now - LaunchedAt < .4f && !string.IsNullOrEmpty( FlightAudio ) )
		{
			_flightAudio = SatelliteSpatialAudio.Play( FlightAudio, WorldPosition, .025f );
			if ( _flightAudio is not null ) _flightAudio.Time = MathX.Clamp( Time.Now - LaunchedAt, 0f, .4f );
		}
		if ( !Networking.IsHost || IsProxy ) EnsureExhaustVisual();
	}

	internal void EnsureExhaustVisual()
	{
		if ( Field || Gravity || Exhaust.IsValid() ) return;
		var exhaustRoot = new GameObject( GameObject, true, "Aircraft projectile exhaust" );
		exhaustRoot.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		exhaustRoot.NetworkMode = NetworkMode.Never;
		Exhaust = SatelliteFxMesh.AddGlow( exhaustRoot );
	}

	protected override void OnUpdate()
	{
		if ( !_heardFall && FlightAudio == "bomb_fall" && ContactSeconds > .10f )
		{
			var remaining = ContactSeconds - (Time.Now - LaunchedAt);
			if ( remaining <= 2.55f && remaining > 0f )
			{
				_heardFall = true;
				_flightAudio = SatelliteSpatialAudio.Play( FlightAudio, WorldPosition, .015f );
				if ( _flightAudio is not null ) _flightAudio.Time = 2.55f - remaining;
			}
		}
		if ( _flightAudio is not null ) _flightAudio.Position = WorldPosition;
		if ( Exhaust.IsValid() )
		{
			var flicker = Rotation.FromYaw( Time.Now * 2100f ).Forward.y;
			var length = 66f + flicker * 9f;
			var tail = Impact == (int)SatelliteFx.ShellImpact ? 12f : 23f;
			Exhaust.LocalPosition = Vector3.Backward * (tail + length * .46f);
			Exhaust.Enabled = true;
			Exhaust.Attributes.Set( "ExhaustOrigin", Exhaust.WorldPosition );
			Exhaust.Attributes.Set( "ExhaustAxis", WorldRotation.Forward / length );
			SatelliteFxMesh.Glow( Exhaust, new Vector3( length, 17f, 17f ), new Vector3( 1f, .39f, .08f ), 6f + flicker );
			if ( SatelliteVfxSettings.GetQuality() >= 2 ) UpdateTrail( WorldPosition - WorldRotation.Forward * (tail + 38f) );
		}
	}

	private void UpdateTrail( Vector3 tail )
	{
		// Leave the last puffs in world space to disperse after impact.
		if ( !_trail.IsValid() )
		{
			// A detached trail still consumes its share until its last puff fades.
			if ( (float)_trailRetryIn > 0f ) return;
			var count = 0;
			foreach ( var trail in Scene.GetAllComponents<SatelliteSmokeTrail>() )
			{
				if ( !trail.IsRocketTrail ) continue;
				if ( ++count >= 8 ) { _trailRetryIn = .25f; return; }
			}
			using var scope = Scene.Push();
			var root = new GameObject( true, "Aircraft rocket trail" );
			root.NetworkMode = NetworkMode.Never;
			root.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			root.Tags.Add( "satellite_fx" );
			root.WorldPosition = tail;
			_trail = root.Components.Create<SatelliteSmokeTrail>( true );
			_trail.AircraftSource = Source.IsValid() ? Source : GameObject;
			_trail.Configure( new Color( .76f, .75f, .72f, .67f ), .28f, 45f, 54f, 18 );
			_trailAnchor = tail;
			_trail.Emit( tail, WorldRotation.Forward );
			return;
		}
		const float spacing = 36f;
		var delta = tail - _trailAnchor;
		var distance = delta.Length;
		if ( distance < spacing ) return;
		// Bound catch-up work on a slow frame or a network position jump.
		if ( distance > spacing * 8f ) { _trailAnchor = tail; _trail.Emit( tail, WorldRotation.Forward ); return; }
		var step = delta.Normal * spacing;
		for ( var offset = spacing; offset <= distance; offset += spacing )
		{
			_trailAnchor += step;
			_trail.Emit( _trailAnchor, delta.Normal );
		}
	}

	private void StopFlightAudio()
	{
		_flightAudio?.Stop( .025f );
		_flightAudio = null;
	}

	protected override void OnDisabled() => StopFlightAudio();
	protected override void OnDestroy() => StopFlightAudio();
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		if ( _age > 12f ) { StopFlightAudio(); GameObject.Destroy(); return; }
		var acceleration = Gravity ? Scene.PhysicsWorld.Gravity : Vector3.Zero;
		if ( _pila && PilaTarget.IsValid() )
		{
			var plane = PilaTarget.GetComponent<AircraftController>();
			var toward = (SatellitePila.Center( PilaTarget ) - WorldPosition).Normal;
			var forward = _velocity.Normal;
			if ( !plane.IsValid() || !plane.Damage.IsValid() || plane.Damage.Destroyed ||
				Vector3.Dot( forward, toward ) < .81f ) PilaTarget = null;
			else
			{
				var turn = toward - forward;
				var limit = Time.Delta * 1.05f;
				if ( turn.Length > limit ) turn = turn.Normal * limit;
				_velocity = (forward + turn).Normal * InitialVelocity.Length;
			}
		}
		var end = SatelliteAircraftProjectile.DropAt( acceleration, WorldPosition, _velocity, Time.Delta );
		_velocity += acceleration * Time.Delta;
		var trace = Scene.Trace.Sphere( 3f, WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "sky", "trigger", "satellite_fx" );
		if ( Source.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Source );
		if ( Owner.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Owner );
		var hit = trace.Run();
		if ( hit.StartedSolid ) { StopFlightAudio(); GameObject.Destroy(); return; }
		if ( hit.Hit )
		{
			StopFlightAudio();
			var position = hit.EndPosition + hit.Normal * 4f;
			if ( Field ) SpawnField( position );
			else
			{
				var airframe = hit.GameObject?.GetComponentInParent<AircraftController>();
				var hull = hit.GameObject?.Root;
				// Pilot-released bombs share the contact rule with a bombing run.
				bool bomb = Gravity && Impact == (int)SatelliteFx.BombImpact && Damage > 0f;
				GameObject exclude = bomb ? SatelliteStrikeSystem.MountVehicleHit( hit.GameObject, hit.EndPosition, position, Owner, Source, 3, "st_bomb_direct" ) : null;
				if ( !exclude.IsValid() && (airframe.IsValid() && airframe.Damage.IsValid() || hull.IsValid() && hull.Tags.Has( "st_armor" )) )
				{
					var strike = new DamageInfo( _pila && airframe.IsValid() ? 1750f : Damage, Owner, Source ) { Origin = WorldPosition, Position = hit.EndPosition };
					strike.Tags.Add( "explosion" );
					if ( AirLaunched && !Gravity ) strike.Tags.Add( "st_air_rocket" );
					exclude = airframe.IsValid() ? airframe.GameObject : hull;
					if ( airframe.IsValid() ) airframe.Damage.ApplyDamage( strike );
					else hull.GetComponent<Component.IDamageable>()?.OnDamage( strike );
				}
				var damage = new DamageInfo( Damage, Owner, Source ) { Origin = position, Position = position };
				damage.Tags.Add( "explosion" );
				if ( AirLaunched ) damage.Tags.Add( "st_air_blast" );
				RadiusDamage.ApplyDamage( new Sphere( position, Radius ), damage, bomb ? .72f : .16f, exclude ?? Source, true );
				// Native radius falloff uses the damageable's origin. A small blast can hit a
				// large hull while that origin is outside its radius and deal zero damage.
				// Top up the actual contact victim to the profile's full damage; nearby
				// victims keep native falloff/occlusion and the contact never receives two full hits.
				var contact = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
				if ( exclude is null && contact is Component target && target.IsValid() && Damage > 0f )
				{
					var falloff = MathX.Clamp( 1f - (target.WorldPosition - position).Length / (Radius > 1f ? Radius : 1f), 0f, 1f );
					var remainder = Damage * (1f - falloff);
					if ( remainder > .001f )
					{
						var direct = new DamageInfo( remainder, Owner, Source ) { Origin = position, Position = hit.EndPosition };
						direct.Tags.Add( "explosion" );
						contact.OnDamage( direct );
					}
				}
				AircraftEffects.Present( Scene, position, (SatelliteFx)Impact, 8f, bomb ? Radius * .31f : MathX.Clamp( Radius * .28f, 24f, 90f ),
					audioOverride: Impact == (int)SatelliteFx.ShellImpact ? "rocket_report" : null, ignoreHull: airframe?.GameObject );
			}
			GameObject.Destroy();
			return;
		}
		WorldPosition = end;
		if ( _velocity.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( _velocity.Normal );
	}

	private void SpawnField( Vector3 position )
	{
		var ability = Source.IsValid() ? Source.GetComponent<AircraftAbilitySystem>() : null;
		if ( AircraftAbilitySystem.FieldSlotsInUse( Scene, GameObject ) >= 12 ) { ability?.ReportFieldCapacityFailure(); return; }
		// Gameplay is host-owned and survives a missing, culled or separately removed visual.
		var field = new GameObject( false, "Aircraft ability field" );
		field.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		field.NetworkMode = NetworkMode.Never;
		field.WorldPosition = position;
		var area = field.Components.Create<AircraftAbilityField>( true );
		area.Owner = Owner;
		area.Source = Source;
		area.Radius = Radius;
		area.Damage = Damage;
		area.Duration = FieldDuration;
		field.Enabled = true;
		AircraftEffects.Present( Scene, position, SatelliteFx.ScreenSmoke, FieldDuration, Radius, sustainAudio: "field_hum" );
	}
}

// One host pulse per second, independent of render rate and particle LOD.
public sealed class AircraftAbilityField : Component
{
	public GameObject Owner { get; set; }
	public GameObject Source { get; set; }
	public float Radius { get; set; }
	public float Damage { get; set; }
	public float Duration { get; set; }
	private TimeSince _age;
	private TimeUntil _pulseIn;
	protected override void OnStart() { _age = 0f; _pulseIn = .5f; }
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || IsProxy ) return;
		if ( _age >= Duration ) { GameObject.Destroy(); return; }
		if ( (float)_pulseIn > 0f ) return;
		_pulseIn = 1f;
		var damage = new DamageInfo( Damage, Owner, Source ) { Origin = WorldPosition, Position = WorldPosition };
		damage.Tags.Add( "aircraft_field" );
		RadiusDamage.ApplyDamage( new Sphere( WorldPosition, Radius ), damage, 0f, Source, true );
	}
}




