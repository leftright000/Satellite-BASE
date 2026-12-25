using Sandbox;

public static class AircraftFlightPhysics
{
	public static void Configure( AircraftController craft )
	{
		var body = craft.Body;
		var config = craft.Configuration;
		body.MassOverride = config.Mass;
		body.InertiaTensor = config.Inertia;
		body.InertiaTensorRotation = Rotation.Identity;
		body.Gravity = true;
		body.GravityScale = 1f;
		body.LinearDamping = 0f;
		body.AngularDamping = .05f;
		body.EnhancedCcd = true;
		body.CollisionEventsEnabled = true;
		// Native self impact damage becomes normal contact speed for our Prop adapter.
		// The native other-body branch retains its separate 1.2 gameplay multiplier.
		body.EnableImpactDamage = true;
		body.MinImpactDamageSpeed = 125f;
		body.ImpactDamage = 125f;
	}

	public static void Step( AircraftController craft, float dt )
	{
		if ( !craft.Body.IsValid() || !Networking.IsHost ) return;
		if ( craft.Configuration.Rotorcraft ) HelicopterFlightPhysics.Step( craft, dt );
		else FixedWingFlightPhysics.Step( craft, dt );
	}

	internal static float Engine( AircraftController c ) => c.Damage.IsValid() ? c.Damage.EngineEfficiency : 1f;
	internal static float Controls( AircraftController c ) => c.Damage.IsValid() ? c.Damage.ControlEfficiency : 1f;
	internal static float Lift( AircraftController c ) => c.Damage.IsValid() ? c.Damage.LiftEfficiency : 1f;
	internal static bool Destroyed( AircraftController c ) => c.Damage.IsValid() && c.Damage.Destroyed;
	internal static float Radians( float degrees ) => degrees * .0174532925f;
	internal static float Maximum( float left, float right ) => left > right ? left : right;
	internal static float Absolute( float value ) => value < 0f ? -value : value;
	internal static Vector3 Limit( Vector3 value, float maximum ) => value.Length > maximum ? value.Normal * maximum : value;

	// Convert desired local angular acceleration to torque through the configured inertia tensor.
	internal static void Torque( AircraftController c, Vector3 acceleration )
	{
		var inertia = c.Damage.IsValid() && c.Damage.CurrentMass > 0f ? c.Damage.CurrentInertia : c.Configuration.Inertia;
		// Ease into changes of attitude without reducing the requested steady turn rates.
		var limited = Limit( acceleration, 8f ) * .9f;
		var torque = new Vector3( limited.x * inertia.x, limited.y * inertia.y, limited.z * inertia.z );
		c.Body.ApplyTorque( c.WorldRotation * torque );
	}

	internal static void Force( AircraftController c, Vector3 acceleration ) => c.Body.ApplyForce( acceleration * (c.Damage.IsValid() && c.Damage.CurrentMass > 0f ? c.Damage.CurrentMass : c.Configuration.Mass) );

	// Equal loads on a symmetrical vehicle collapse to a single center force.
	// Keep original rated forces after a separation. The body itself is now lighter.
	internal static void AirframeLoads( AircraftController c, Vector3 thrust, float lift, Vector3 resistance, float forward )
	{
		var d = c.Damage;
		var r = c.WorldRotation;
		if ( !d.IsValid() || !d.Unbalanced )
		{
			Force( c, thrust + r.Up * lift + resistance );
			return;
		}
		var body = c.Body;
		var origin = c.WorldPosition + r * (body.MassCenter - d.Balance);
		var mass = c.Configuration.Mass;
		float total = d.AvailablePower * d.MotorCount;
		if ( total > .001f && thrust.LengthSquared > .001f )
		{
			for ( int i = 0; i < d.MotorCount; i++ )
			{
				float share = d.Output( i ) / total;
				if ( share > 0f ) body.ApplyForceAt( origin + r.Left * d.EnginePoint( i ).y, thrust * (mass * share) );
			}
		}
		var surfaces = d.Sections;
		float pressure = MathX.Clamp( forward / c.Configuration.LiftSpeed, 0f, 1.5f );
		for ( int i = 0; i < 2; i++ )
		{
			float strength = i == 0 ? surfaces.x : surfaces.y;
			var at = origin + r.Left * (i == 0 ? d.Arm : -d.Arm);
			float local = Vector3.Dot( body.GetVelocityAtPoint( at ) - body.Velocity, r.Up );
			float damping = MathX.Clamp( local * .62f, -260f, 260f ) * pressure;
			float flap = d.ControlWear == 0 ? 1f : d.ControlTravel( 2 + i );
			float extension = c.GearUp ? 0f : MathX.Clamp( 1f - forward / c.Configuration.MaxSpeed, 0f, 1f );
			float load = lift * (.14f + .86f * strength * (1f - .22f * extension * (1f - flap))) - damping * strength;
			float drag = 44f * pressure * pressure * (1f - strength);
			body.ApplyForceAt( at, (r.Up * load - r.Forward * drag) * (.5f * mass) );
		}
		Force( c, resistance );
	}
}

public static class HelicopterFlightPhysics
{
	public static void Step( AircraftController c, float dt )
	{
		var config = c.Configuration;
		var rotation = c.WorldRotation;
		var velocity = c.Body.Velocity - c.Wind;
		var angular = rotation.Inverse * c.Body.AngularVelocity;
		var gravity = c.Scene.PhysicsWorld.Gravity.Length;
		var running = AircraftFlightPhysics.Destroyed( c ) ? 0f : c.Spool * c.Spool;
		var engine = AircraftFlightPhysics.Engine( c );
		var control = AircraftFlightPhysics.Controls( c );
		var lift = AircraftFlightPhysics.Lift( c );
		var lost = c.LostRotors & 3;
		float yawDrive = 1f, imbalance = 0f;
		if ( c.Damage.IsValid() )
		{
			var d = c.Damage;
			float upper = d.RotorStrength( 0 );
			float lower = d.RotorStrength( 1 );
			if ( d.TailDrive )
			{
				lift *= upper;
				yawDrive = lower * d.Sections.z;
				imbalance = upper * (1f - yawDrive);
			}
			else
			{
				lift *= (upper + lower) * .5f;
				yawDrive = upper * lower;
				imbalance = upper - lower;
			}
		}
		else if ( lost != 0 ) lift *= lost == 3 ? 0f : .45f;
		// Reduce available climb thrust as the rotor approaches its climb rate.
		var climb = MathX.Clamp( velocity.z / 135f, 0f, 1f );
		// Blend out the low hover regime over the first few metres.
		var clear = c.Altitude < 0f ? 1f : MathX.Clamp( c.Altitude / 5f, 0f, 1f );
		var authority = c.Collective > 0f ? (.066f + .114f * clear) * (1f - .53f * climb) : .12f + .09f * clear;
		var collective = 1f + c.Collective * (config.ThrustAcceleration - 1f) * authority;
		// Leave load on the struts at idle. Raising collective gradually unloads them.
		var unloaded = MathX.Clamp( c.Collective / .82f, 0f, 1f );
		if ( c.Grounded ) collective *= .72f + .28f * unloaded * unloaded * (3f - 2f * unloaded);
		var thrust = gravity * running * engine * lift * collective;
		var airDrag = config.Drag + velocity.Length / (config.MaxSpeed * 3f);
		// Blend in faster level flight above the ground. Preserve autorotation,
		// hover braking and the existing vertical thrust curve.
		var cruise = c.Grounded || c.Hover ? 0f : clear * running * engine * lift;
		airDrag *= 1f - .12f * cruise;
		// Hover braking is powered assistance. Failed engines/controls/lift must not
		// retain a full-strength lateral brake merely because rotor spool is coasting.
		var hoverAuthority = c.Hover && c.Difficulty != AircraftDifficulty.Hardcore && running > .7f ? engine * control * lift : 0f;
		var horizontalDrag = airDrag + (1.1f - airDrag) * hoverAuthority;
		// Damp vertical motion using spare lift along the rotor axis. Blend out
		// as the pilot raises/lowers collective or the rotor tilts away from upright.
		var trim = c.Difficulty == AircraftDifficulty.Hardcore ? 0f : (c.Hover ? hoverAuthority : .74f * engine * control * lift);
		var hoverTrim = trim * running * (1f - AircraftFlightPhysics.Absolute( c.Collective ));
		var verticalCorrection = MathX.Clamp( -c.Body.Velocity.z * 1.4f, -gravity * .5f, gravity * .5f );
		thrust += verticalCorrection * hoverTrim * MathX.Clamp( rotation.Up.z, 0f, 1f );
		var damping = velocity.WithZ( 0f ) * -horizontalDrag + Vector3.Up * (-velocity.z * .48f);
		var rotorForce = rotation.Up * thrust;
		AircraftFlightPhysics.Force( c, rotorForce + rotorForce.WithZ( 0f ) * (.055f * cruise) + damping );

		// Neutral controls damp rotation without commanding a horizon. Shift supplies explicit axes.
		var axes = c.Axes * control * running;
		var desiredRate = new Vector3( AircraftFlightPhysics.Radians( axes.y * config.RollRate ), AircraftFlightPhysics.Radians( axes.x * config.PitchRate ), 0f );
		var acceleration = (desiredRate - angular) * (c.Difficulty == AircraftDifficulty.Hardcore ? 1.7f : config.AngularResponse);
		if ( c.Hover && c.Difficulty != AircraftDifficulty.Hardcore )
		{
			var desired = Rotation.From( new Angles( axes.x * config.MaxTilt, rotation.Angles().yaw, axes.y * config.MaxTilt ) );
			var tiltError = rotation.Inverse * Vector3.Cross( rotation.Up, desired.Up );
			acceleration = tiltError * config.AngularResponse - angular * config.AngularDamping;
		}
		acceleration.z = (-AircraftFlightPhysics.Radians( axes.z * config.YawRate ) - angular.z) * config.AngularResponse;
		acceleration = acceleration * (running * engine * control * lift) - angular * .08f;
		acceleration.z = acceleration.z * yawDrive + (1f - yawDrive) * -angular.z * .65f + imbalance * running * engine * 2.45f;
		if ( c.Damage.IsValid() && c.Damage.Unbalanced )
		{
			acceleration.x += (c.Damage.Sections.x - c.Damage.Sections.y) * running * .95f;
			acceleration.y += (1f - c.Damage.Sections.z) * running * .86f;
		}
		var buffet = Rotation.FromYaw( Time.Now * 173f ).Forward;
		acceleration += new Vector3( buffet.x, buffet.y, buffet.x * .4f ) * ((1f - control) * (1f - control) * running * .3f);
		if ( c.Grounded && c.Spool < .3f ) acceleration = -angular * 2f;
		AircraftFlightPhysics.Torque( c, acceleration );
	}
}

public static class FixedWingFlightPhysics
{
	public static void Step( AircraftController c, float dt )
	{
		var config = c.Configuration;
		var rotation = c.WorldRotation;
		var air = c.Body.Velocity - c.Wind;
		var local = rotation.Inverse * air;
		var forward = AircraftFlightPhysics.Maximum( local.x, 0f );
		var gravity = c.Scene.PhysicsWorld.Gravity.Length;
		var destroyed = AircraftFlightPhysics.Destroyed( c );
		var engine = destroyed ? 0f : AircraftFlightPhysics.Engine( c );
		// Ease the low-speed lift loss only in flight. Keep rotation speed on
		// the runway, and retain the original stall envelope on Hardcore.
		var assistedJet = c.IsJet && !c.Grounded && c.Difficulty != AircraftDifficulty.Hardcore;
		var stallSpeed = config.StallSpeed * (assistedJet ? .82f : 1f);
		var authority = MathX.Clamp( forward / stallSpeed, 0f, 1.25f );
		var liftRatio = forward / (config.LiftSpeed * (assistedJet ? .88f : 1f));
		// Vertical air motion relative to the wing changes lift, with bounded stall loss.
		var incidence = MathX.Clamp( -local.z / AircraftFlightPhysics.Maximum( forward, 100f ), -.7f, .7f );
		var stall = MathX.Clamp( 1f - AircraftFlightPhysics.Maximum( AircraftFlightPhysics.Absolute( incidence ) - .30f, 0f ) * 2f, .15f, 1f );
		if ( assistedJet )
		{
			var separation = MathX.Clamp( (AircraftFlightPhysics.Absolute( incidence ) - .38f) / .32f, 0f, 1f );
			stall = 1f - .68f * separation * separation * (3f - 2f * separation);
		}
		var pressure = MathX.Clamp( liftRatio * liftRatio, 0f, 2f );
		// Gameplay trim caps neutral lift at weight. Incidence still produces manoeuvre lift.
		var liftFactor = MathX.Clamp( (MathX.Clamp( pressure, 0f, 1f ) + pressure * incidence * 2.8f) * stall, -.7f, 3.4f );
		// Throttle alone must leave weight on the wheels even above trim speed.
		// Upward mouse input (negative pitch) releases this limit for rotation.
		var rotationInput = MathX.Clamp( (-c.Axes.x - .035f) / .32f, 0f, 1f );
		var rotationSpeed = MathX.Clamp( (liftRatio - .78f) / .22f, 0f, 1f );
		// In a bank some lift goes into turning. Let an active pull command
		// load the wing sooner, without steering, levelling or holding altitude.
		if ( assistedJet && !destroyed && rotationInput > 0f )
		{
			var bank = rotation.Left.z * rotation.Left.z;
			var upright = MathX.Clamp( (rotation.Up.z - .12f) / .38f, 0f, 1f );
			var airflow = MathX.Clamp( pressure - 1f, 0f, 1f ) * stall;
			liftFactor = MathX.Clamp( liftFactor + 1.65f * bank * upright * airflow * rotationInput, -.7f, 3.4f );
		}
		var onWheels = .65f + rotationInput * rotationSpeed * .75f;
		if ( c.Grounded && liftFactor > onWheels ) liftFactor = onWheels;
		// Ground effect while the crew rotates the heavy airframe. No lift bonus for throttle alone.
		if ( c.Kind == AircraftKind.Bomber && c.Altitude >= 0f && c.Altitude < 9f )
			liftFactor += .18f * rotationSpeed * rotationInput * (1f - c.Altitude / 9f);
		var lift = gravity * liftFactor * AircraftFlightPhysics.Lift( c );
		var brake = destroyed ? 0f : c.WheelBrake;
		var throttle = brake > 0f ? 0f : c.Throttle * c.Spool * engine;
		// Dry thrust and airframe drag are independent of afterburner state.
		var accelerationLimit = config.ThrustAcceleration;
		var dragCoefficient = 0f;
		if ( c.Kind == AircraftKind.Bomber )
		{
			// Give the turboprops climb reserve once the wheels clear the runway.
			// Keep the level-flight speed limit and all engine/propeller damage factors.
			float climb = c.Grounded ? 0f : c.Altitude < 0f ? 1f : MathX.Clamp( c.Altitude / 6f, 0f, 1f );
			accelerationLimit += 88f * climb * climb * (3f - 2f * climb);
			dragCoefficient = accelerationLimit / (config.MaxSpeed * config.MaxSpeed);
		}
		else
		{
			// Reserve available immediately after rotation, even in a slow climb.
			// Ramp out the runway limit by height instead of requiring a fast dive.
			var dry = config.ThrustAcceleration * 3.45f;
			var rise = c.Altitude < 0f ? 1f : MathX.Clamp( c.Altitude / 4f, 0f, 1f );
			var fraction = c.Grounded ? .34f : .65f + .35f * rise * rise * (3f - 2f * rise);
			accelerationLimit = dry * fraction * (1f + .74f * c.Afterburner);
			// Balance linear and quadratic drag at the configured dry cruise speed.
			dragCoefficient = (dry - .012f * config.MaxSpeed) / (config.MaxSpeed * config.MaxSpeed);
		}
		var drag = -air * (air.Length * dragCoefficient + .012f);
		var sideForce = rotation.Left * (-local.y * (.22f + authority * .65f));
		var verticalDamping = rotation.Up * (-local.z * authority * .6f);
		var thrust = rotation.Forward * (accelerationLimit * throttle);
		// Wheel brakes oppose ground motion; a stationary aircraft must not accelerate
		// merely because the relative airflow contains a crosswind.
		var brakes = c.Body.Velocity.WithZ( 0f ) * (-brake * .75f);
		AircraftFlightPhysics.AirframeLoads( c, thrust, lift, drag + sideForce + verticalDamping + brakes, forward );

		var control = AircraftFlightPhysics.Controls( c ) * (destroyed ? 0f : authority);
		var angular = rotation.Inverse * c.Body.AngularVelocity;
		// Soften the faster profiles more than the heavy ones. Tune the demand here
		// so the adjustment also applies to aircraft with a cached configuration.
		var maxRollRate = config.RollRate - AircraftFlightPhysics.Maximum( config.RollRate - 18f, 0f ) * .45f;
		// Airflow still strengthens damping at speed without boosting the requested roll rate.
		var rollRate = c.Axes.y * maxRollRate / AircraftFlightPhysics.Maximum( authority, 1f );
		// A and D are roll commands, not a bank-angle target. Keep the gentler
		// production roll rate, but never taper it at 45/58 degrees: pilots may
		// continue a commanded barrel roll through inverted flight in every mode.
		// Blend out the rotation-rate limit as the aircraft clears the runway.
		var clearance = c.Grounded ? 0f : c.Altitude < 0f ? 1f : MathX.Clamp( c.Altitude / 10f, 0f, 1f );
		clearance = clearance * clearance * (3f - 2f * clearance);
		var rotationRate = c.Kind == AircraftKind.Bomber ? 8f : 9f;
		var pitchRate = rotationRate * (c.Grounded ? rotationSpeed : 1f) * (1f - clearance) + config.PitchRate * clearance;
		var desiredRate = new Vector3( AircraftFlightPhysics.Radians( rollRate ), AircraftFlightPhysics.Radians( c.Axes.x * pitchRate / AircraftFlightPhysics.Maximum( authority, 1f ) ), -AircraftFlightPhysics.Radians( c.Axes.z * config.YawRate ) ) * control;
		// Control-surface rate damping needs airflow, just like the requested angular rate.
		// A wreck retains passive drag/fin forces, but no pilot or attitude stabilization.
		var response = config.AngularResponse * control * (c.Difficulty == AircraftDifficulty.Hardcore ? .55f : 1f);
		var parts = c.Damage;
		if ( parts.IsValid() && parts.ControlWear != 0 )
		{
			float left = parts.ControlTravel( 0 ), right = parts.ControlTravel( 1 );
			float port = parts.ControlTravel( 4 ), starboard = parts.ControlTravel( 5 );
			// A single elevator still pitches, with an off-axis moment while pulling.
			desiredRate.x = desiredRate.x * (.14f + .43f * (left + right)) + desiredRate.y * (port - starboard) * .32f;
			desiredRate.y *= .1f + .45f * (port + starboard);
			desiredRate.z *= .14f + .86f * parts.ControlTravel( 6 );
		}
		var acceleration = (desiredRate - angular) * response - angular * .08f;
		// The fin turns the nose into the relative airflow during a banked turn.
		// This is aerodynamic stability, independent of optional attitude assistance.
		acceleration.z += MathX.Clamp( local.y / AircraftFlightPhysics.Maximum( forward, config.StallSpeed ), -.5f, .5f ) * authority * 2.4f;
		if ( c.Damage.IsValid() && c.Damage.Unbalanced )
		{
			var hp = c.Damage.Sections;
			float rollSurface = (hp.x + hp.y) * .5f;
			float tail = hp.z;
			acceleration.x *= rollSurface * rollSurface;
			acceleration.y *= tail;
			acceleration.z *= tail;
			// A damaged fin loses trim and leaves only passive air resistance.
			acceleration.y += (1f - tail) * (authority * .72f - angular.y * .43f);
			acceleration.z -= angular.z * (1f - tail) * .53f;
			acceleration.x -= angular.x * (1f - rollSurface) * 1.08f;
		}
		var damage = 1f - AircraftFlightPhysics.Controls( c );
		var buffet = Rotation.FromYaw( Time.Now * 139f ).Forward;
		acceleration += new Vector3( buffet.x, buffet.y, buffet.x * .3f ) * (damage * damage * authority * .3f);
		// Below stall speed an airborne wing loses pitch authority and drops its nose.
		if ( !destroyed && !c.Grounded && forward < stallSpeed ) acceleration.y += .22f * (1f - authority);
		if ( !destroyed && c.Grounded && forward < config.StallSpeed * .5f ) acceleration.x = -angular.x * 2f;
		AircraftFlightPhysics.Torque( c, acceleration );
	}
}
