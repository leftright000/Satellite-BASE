using Sandbox;

// Adapted and re-rigged feed assemblies, CC BY 4.0 https://creativecommons.org/licenses/by/4.0/
// WW1 Maxim MG08 by Javier Benitez https://sketchfab.com/3d-models/19b07d2f38f14f5f9c8d9d9c8e458f71
// Vickers Machine Gun by Samuel Thomas https://sketchfab.com/3d-models/6e4671d1cc214d50b899a7cc66b63e9f
// MG08 Ammo Box - WW1 by MrJamieMcC https://sketchfab.com/3d-models/a8cc0085ca024f77be1a4b5505d04e65

// Separated meshes, texture and pivot adaptations from the same CC BY 4.0 subpacks:
// PKM Machine Gun by Li Zheng https://sketchfab.com/3d-models/79bc67a78b434e65950f0257fe5f09a5
// Browning M1919 machine gun by Melvin Stubbe https://sketchfab.com/3d-models/3cb12ac3b5564ae8ae87732a7dc6a5da
// PaK 40 by Sellpet https://sketchfab.com/3d-models/cb0bc9257b334483ae8e72c1adb96da7
// New Maxim and Vickers frames, mounts and cranks are original meshes.
// Positions are mesh-local. Each interval spans a single cartridge, including bends.
internal sealed class SatelliteAmmoBelt
{
	private GameObject _frame;
	private Vector3[] _in, _out;
	private GameObject[] _rounds, _empty;
	private float _step;
	private int _type;
	private int _shown = -1;
	private float _phase = -1f;
	private float _reload = -1f;
	private int _discard;
	private float _cycle;
	private GameObject _cover, _shield;
	private float _linkShot;
	private float _sway, _flutter;
	private bool _settling;
	private const string Folder = "models/satellite_support/ground/feed/";

	internal static void Swap( GameObject parent, string part, string asset )
	{
		if ( !parent.IsValid() ) return;
		foreach ( var child in parent.Children )
		{
			if ( child.Name != part ) continue;
			var mesh = child.GetComponent<ModelRenderer>( true );
			var replacement = Model.Load( Folder + asset + ".vmdl" );
			if ( mesh.IsValid() && replacement.IsValid() && !replacement.IsError ) mesh.Model = replacement;
			break;
		}
	}
	internal static GameObject Fit( GameObject parent, string asset, Vector3 pivot )
	{
		var part = new GameObject( parent, true, asset );
		part.NetworkMode = NetworkMode.Never;
		part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		part.LocalPosition = pivot;
		part.AddComponent<ModelRenderer>().Model = Model.Load( Folder + asset + ".vmdl" );
		return part;
	}
	private void Install( SatelliteGroundWeapon gun )
	{
		// Subpacks can have an older installed prefab. Retain all references and motion parents.
		_linkShot = gun.FiredAt;
		if ( _type < 2 && !string.IsNullOrEmpty( gun.Rig ) ) return;
		if ( _type == 3 || _type == 4 )
		{
			var key = _type == 3 ? "mx_" : "vk_";
			Swap( _frame, "barrel", key + "barrel" );
			Swap( _frame, "slide", key + "slide" );
			Swap( _frame, "gun_ammo", key + "gun_ammo" );
			Swap( gun.GameObject, "carriage", key + "carriage" );
			Swap( gun.Traverse, "carriage", key + "carriage" );
			if ( _type == 3 ) _shield = Fit( _frame, "mx_shield", Vector3.Zero );
			if ( _type == 4 ) Swap( gun.Traverse, "fork", "vk_fork" );
			return;
		}
		var model = _type == 0 ? "hb" : _type == 1 ? "ds" : _type == 2 ? "br" : "pk";
		var pivot = _type switch
		{
			0 => new Vector3( -4.56f,0,4.52f ), 1 => new Vector3( -5.19f,0,4.68f ),
			2 => new Vector3( -1.69f,0,3.45f ), _ => new Vector3( -1.58f,0,3.98f )
		};
		Swap( _frame, _type == 0 ? "gun_body" : _type == 1 ? "gun_main" : "barrel", model + "_body" );
		_cover = Fit( _frame, model + "_lid", pivot );
		if ( _type == 5 )
		{
			Swap( _frame, "gun_ammo", "pk_gun_ammo" );
			Fit( gun.Traverse, "pk_yoke", Vector3.Zero );
		}
	}
	private GameObject Make( bool live )
	{
		var go = new GameObject( _frame, true, live ? "Feed cartridge" : "Spent belt" );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var name = _type == 2 || _type == 3 || _type == 4 ? "web" : "link";
		go.AddComponent<ModelRenderer>().Model = Model.Load( "models/satellite_support/ground/feed/" + name + (live ? "_live.vmdl" : "_spent.vmdl") );
		return go;
	}
	private void Attach( SatelliteGroundWeapon gun )
	{
		_frame = gun.Cradle;
		_type = gun.Rig switch
		{
			"m1919" => 2, "maxim" => 3,
			"vickers" => 4, "pkm" => 5,
			_ => gun.Variant == 6 ? 0 : 1
		};
		switch ( _type )
		{
			case 0:
				_step = 0.92f;
				_in = new Vector3[] { new Vector3( -2.55f, 2.27f, 4.03f ), new Vector3( -2.55f, 3.1272f, 4.0134f ), new Vector3( -2.55f, 3.9826f, 3.9601f ), new Vector3( -2.55f, 4.7985f, 3.7048f ), new Vector3( -2.55f, 5.5368f, 3.2723f ), new Vector3( -2.55f, 6.1187f, 2.6464f ), new Vector3( -2.55f, 6.5404f, 1.9017f ), new Vector3( -2.55f, 6.7706f, 1.0778f ), new Vector3( -2.55f, 6.8931f, 0.2293f ), new Vector3( -2.55f, 6.9863f, -0.623f ), new Vector3( -2.55f, 7.1031f, -1.4724f ), new Vector3( -2.55f, 7.2802f, -2.3111f ), new Vector3( -2.55f, 7.5005f, -3.1397f ), new Vector3( -2.55f, 7.75f, -3.96f ), new Vector3( -2.55f, 8.01f, -4.78f ), new Vector3( -2.55f, 8.29f, -5.60f ), new Vector3( -2.55f, 8.52f, -6.45f ), new Vector3( -2.55f, 8.65f, -7.32f ), new Vector3( -2.55f, 8.69f, -8.19f ) };
				_out = new Vector3[] { new Vector3( -2.55f, -1.55f, 4.03f ), new Vector3( -2.55f, -2.4024f, 4.0002f ), new Vector3( -2.55f, -3.2351f, 3.8504f ), new Vector3( -2.55f, -3.7715f, 3.2088f ), new Vector3( -2.55f, -3.976f, 2.3814f ), new Vector3( -2.55f, -4.0967f, 1.537f ), new Vector3( -2.55f, -4.1778f, 0.6879f ), new Vector3( -2.55f, -4.2444f, -0.1626f ), new Vector3( -2.55f, -4.307f, -1.0134f ), new Vector3( -2.55f, -4.3599f, -1.8648f ), new Vector3( -2.55f, -4.3964f, -2.7171f ), new Vector3( -2.55f, -4.41f, -3.57f ) };
				break;
			case 1:
				_step = 1.03f;
				_in = new Vector3[] { new Vector3( -10.1f, 2.48f, 3.51f ), new Vector3( -10.1f, 3.4609f, 3.5348f ), new Vector3( -10.1f, 4.439f, 3.6131f ), new Vector3( -10.1f, 5.2691f, 4.0955f ), new Vector3( -10.1f, 6.0293f, 4.712f ), new Vector3( -10.1f, 6.837f, 5.2682f ), new Vector3( -10.1f, 7.7846f, 5.4392f ), new Vector3( -10.1f, 8.7585f, 5.3233f ), new Vector3( -10.1f, 9.708f, 5.0818f ), new Vector3( -10.1f, 10.4234f, 4.426f ), new Vector3( -10.1f, 10.9f, 3.57f ), new Vector3( -10.1f, 11.09f, 2.59f ), new Vector3( -10.1f, 11.15f, 1.6f ), new Vector3( -10.1f, 11.13f, .61f ), new Vector3( -10.1f, 11.05f, -.39f ) };
				_out = new Vector3[] { new Vector3( -10.1f, -2.15f, 3.51f ), new Vector3( -10.1f, -3.0874f, 3.4735f ), new Vector3( -10.1f, -3.9748f, 3.2326f ), new Vector3( -10.1f, -4.4462f, 2.4441f ), new Vector3( -10.1f, -4.6311f, 1.5246f ), new Vector3( -10.1f, -4.7405f, 0.5928f ), new Vector3( -10.1f, -4.8182f, -0.3424f ), new Vector3( -10.1f, -4.889f, -1.2781f ), new Vector3( -10.1f, -4.9504f, -2.2144f ), new Vector3( -10.1f, -4.9937f, -3.1518f ), new Vector3( -10.1f, -5.01f, -4.09f ) };
				break;
			case 2:
				_step = 0.594f;
				_in = new Vector3[] { new Vector3( -1.86f, 1.28f, 2.39f ), new Vector3( -1.86f, 1.8581f, 2.3649f ), new Vector3( -1.86f, 2.4327f, 2.2957f ), new Vector3( -1.86f, 2.9908f, 2.1513f ), new Vector3( -1.86f, 3.4847f, 1.8517f ), new Vector3( -1.86f, 3.9085f, 1.4587f ), new Vector3( -1.86f, 4.2278f, 0.9778f ), new Vector3( -1.86f, 4.4573f, 0.4467f ), new Vector3( -1.86f, 4.64f, -0.1025f ), new Vector3( -1.86f, 4.7993f, -0.6589f ), new Vector3( -1.86f, 4.9407f, -1.2202f ), new Vector3( -1.86f, 5.0569f, -1.7872f ), new Vector3( -1.86f, 5.14f, -2.36f ), new Vector3( -1.86f, 5.22f, -2.93f ), new Vector3( -1.86f, 5.32f, -3.50f ), new Vector3( -1.86f, 5.39f, -4.08f ), new Vector3( -1.86f, 5.42f, -4.66f ), new Vector3( -1.86f, 5.46f, -5.24f ) };
				_out = new Vector3[] { new Vector3( -1.86f, -0.92f, 2.39f ), new Vector3( -1.86f, -1.5035f, 2.3766f ), new Vector3( -1.86f, -2.0853f, 2.3315f ), new Vector3( -1.86f, -2.6419f, 2.184f ), new Vector3( -1.86f, -3.0423f, 1.7639f ), new Vector3( -1.86f, -3.2807f, 1.2329f ), new Vector3( -1.86f, -3.4348f, 0.6702f ), new Vector3( -1.86f, -3.5415f, 0.0965f ), new Vector3( -1.86f, -3.6158f, -0.4824f ), new Vector3( -1.86f, -3.6793f, -1.0626f ), new Vector3( -1.86f, -3.7316f, -1.6439f ), new Vector3( -1.86f, -3.767f, -2.2265f ), new Vector3( -1.86f, -3.78f, -2.81f ) };
				break;
			case 3:
				_step = 0.74f;
				_in = new Vector3[] { new Vector3( -1.16f, -2.19f, 6.03f ), new Vector3( -1.16f, -2.9103f, 6.0179f ), new Vector3( -1.16f, -3.6298f, 5.9823f ), new Vector3( -1.16f, -4.3408f, 5.8808f ), new Vector3( -1.16f, -4.9954f, 5.5849f ), new Vector3( -1.16f, -5.4805f, 5.0659f ), new Vector3( -1.16f, -5.7429f, 4.3963f ), new Vector3( -1.16f, -5.9053f, 3.6947f ), new Vector3( -1.16f, -5.99f, 2.98f ) };
				_out = new Vector3[] { new Vector3( -1.16f, 1.83f, 6.03f ), new Vector3( -1.16f, 2.5514f, 6.0091f ), new Vector3( -1.16f, 3.2694f, 5.9362f ), new Vector3( -1.16f, 3.8592f, 5.5492f ), new Vector3( -1.16f, 4.1449f, 4.8943f ), new Vector3( -1.16f, 4.2891f, 4.1873f ), new Vector3( -1.16f, 4.384f, 3.4718f ), new Vector3( -1.16f, 4.4524f, 2.7533f ), new Vector3( -1.16f, 4.5093f, 2.0337f ), new Vector3( -1.16f, 4.5637f, 1.3139f ), new Vector3( -1.16f, 4.613f, 0.5938f ), new Vector3( -1.16f, 4.6532f, -0.1269f ), new Vector3( -1.16f, 4.6801f, -0.8483f ), new Vector3( -1.16f, 4.69f, -1.57f ) };
				break;
			case 4:
				_step = 0.62f;
				_in = new Vector3[] { new Vector3( -2.16f, -2.14f, 2.61f ), new Vector3( -2.16f, -2.7037f, 2.5953f ), new Vector3( -2.16f, -3.266f, 2.5519f ), new Vector3( -2.16f, -3.8209f, 2.4598f ), new Vector3( -2.16f, -4.3101f, 2.1834f ), new Vector3( -2.16f, -4.7212f, 1.7987f ), new Vector3( -2.16f, -5.0434f, 1.3369f ), new Vector3( -2.16f, -5.279f, 0.8253f ), new Vector3( -2.16f, -5.42f, 0.28f ) };
				_out = new Vector3[] { new Vector3( -2.16f, 1.8f, 2.61f ), new Vector3( -2.16f, 2.3835f, 2.5966f ), new Vector3( -2.16f, 2.9653f, 2.5515f ), new Vector3( -2.16f, 3.5219f, 2.404f ), new Vector3( -2.16f, 3.9223f, 1.9839f ), new Vector3( -2.16f, 4.1607f, 1.4529f ), new Vector3( -2.16f, 4.3148f, 0.8902f ), new Vector3( -2.16f, 4.4215f, 0.3165f ), new Vector3( -2.16f, 4.4958f, -0.2624f ), new Vector3( -2.16f, 4.5593f, -0.8426f ), new Vector3( -2.16f, 4.6116f, -1.4239f ), new Vector3( -2.16f, 4.647f, -2.0065f ), new Vector3( -2.16f, 4.66f, -2.59f ) };
				break;
			case 5:
				_step = 0.625f;
				_in = new Vector3[] { new Vector3( -3.68f, -1.16f, 3.97f ), new Vector3( -3.68f, -1.6815f, 3.7669f ), new Vector3( -3.68f, -2.0253f, 3.3402f ), new Vector3( -3.68f, -2.1723f, 2.7988f ), new Vector3( -3.68f, -2.2661f, 2.2451f ), new Vector3( -3.68f, -2.346f, 1.6893f ), new Vector3( -3.68f, -2.4059f, 1.1309f ), new Vector3( -3.68f, -2.43f, 0.57f ) };
				_out = new Vector3[] { new Vector3( -3.68f, 0.93f, 3.93f ), new Vector3( -3.68f, 1.5135f, 3.9166f ), new Vector3( -3.68f, 2.0953f, 3.8715f ), new Vector3( -3.68f, 2.6519f, 3.724f ), new Vector3( -3.68f, 3.0523f, 3.3039f ), new Vector3( -3.68f, 3.2907f, 2.7729f ), new Vector3( -3.68f, 3.4448f, 2.2102f ), new Vector3( -3.68f, 3.5515f, 1.6365f ), new Vector3( -3.68f, 3.6258f, 1.0576f ), new Vector3( -3.68f, 3.6893f, 0.4774f ), new Vector3( -3.68f, 3.7416f, -0.1039f ), new Vector3( -3.68f, 3.777f, -0.6865f ), new Vector3( -3.68f, 3.79f, -1.27f ) };
				break;
		}
		Install( gun );
		if ( gun.Belt.IsValid() ) gun.Belt.Enabled = false;
		if ( _type < 2 )
		{
			var tray = new GameObject( _frame, true, "Ammunition carrier" );
			tray.NetworkMode = NetworkMode.Never;
			tray.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			tray.AddComponent<ModelRenderer>().Model = Model.Load( "models/satellite_support/ground/feed/" + (_type == 0 ? "m2_rail.vmdl" : "dshk_rail.vmdl") );
		}
		_rounds = new GameObject[_in.Length];
		_empty = new GameObject[_out.Length];
		_shown = -1;
	}
	// A full strip is supported at both ends. The hanging return strip has
	// only one anchor, so motion builds along the strip towards the free end.
	private Vector3 Flex( float x, bool live )
	{
		float y = x * x;
		float bend = live ? 4f * x * (1f - x) : x * (.33f + .67f * x);
		var phase = _sway * (1f - .42f * y) + _flutter * (.75f * x - .24f);
		float amount = _step * bend * (live ? .39f : _type == 5 ? .68f : 1.06f);
		return new Vector3( phase, (_type < 3 ? 1f : -1f) * (.63f * phase - .24f * _flutter), .52f * _flutter ) * amount;
	}
	private void Place( GameObject[] list, Vector3[] path, int index, float u, bool live )
	{
		var item = list[index];
		if ( u <= -.86f || u > path.Length - .35f )
		{
			if ( item.IsValid() ) item.Enabled = false;
			return;
		}
		if ( !item.IsValid() ) list[index] = item = Make( live );
		var a = (int)MathX.Clamp( u, 0, path.Length - 2 );
		var start = path[a];
		var end = path[a+1];
		if ( _sway != 0f || _flutter != 0f )
		{
			float den = path.Length - 1f;
			start += Flex( a / den, live );
			end += Flex( (a + 1) / den, live );
		}
		var dir = end - start;
		item.Enabled = true;
		item.LocalPosition = start + dir * (u - a);
		item.LocalRotation = Rotation.FromRoll( Rotation.LookAt( new Vector3( dir.y, dir.z, 0 ) ).Angles().yaw );
		item.LocalScale = new Vector3( _step, _step * 1.025f, _step );
	}
	public Vector3 MoveBox( float slide, float clear, float bring )
	{
		float drop = _type == 1 ? -2.04f + clear * 4.65f : 0f;
		float side = _type < 3 ? 1f : -1f;
		float travel = _type == 5 ? .9f : _type == 1 ? 15.5f : _type == 0 ? 9f : 7f;
		return new Vector3( -2f * bring, side * (clear * travel + bring * 2f), drop - slide * (_type == 5 ? 7f : 2f) - bring * 5f );
	}
	public void Update( SatelliteGroundWeapon gun, float t, float interval, int capacity )
	{
		if ( !_frame.IsValid() || _frame != gun.Cradle ) Attach( gun );
		float age = Time.Now - gun.FiredAt;
		float u = age >= 0f ? Ease( age / (interval * .87f) ) : 1f;
		var pulse = gun.Impulse;
		if ( !pulse.Active && !_settling && _shown == gun.Rounds && _linkShot == gun.FiredAt && u == _phase && _reload == t ) return;
		_settling = pulse.Active;
		float seated = 1f - Ease( t / .082f );
		_sway = pulse.Sway * seated;
		_flutter = pulse.Flutter * seated;
		if ( _shield.IsValid() )
		{
			// Tilt about the shield cutout. The aperture stays on the jacket.
			var pin = new Vector3( 3.78f, 0, 4.34f );
			var twist = (pulse.Rock - .54f * pulse.Metal) * .69f;
			_shield.LocalRotation = new Angles( twist, .36f * pulse.Metal, .51f * pulse.Sway ).ToRotation();
			_shield.LocalPosition = pin - _shield.LocalRotation * pin;
		}
		_shown = gun.Rounds;
		_phase = u;
		_reload = t;
		if ( _cycle != gun.ReadyAt ) { _discard = 0; _cycle = gun.ReadyAt; }
		if ( _cover.IsValid() )
		{
			float lift = Ease( (t - .008f) / .094f ) * Ease( (.966f - t) / .11f );
			float rattle = (pulse.Metal * .39f + pulse.Return * .22f) * (1f - lift);
			_cover.LocalRotation = Rotation.FromPitch( lift * (_type == 5 ? 66f : _type == 1 ? 46f : 71f) + rattle );
		}
		float tail = 1f - u;
		bool fresh = t > .46f;
		float pull = fresh ? 1f - Ease( (t - .65f) / .19f ) : Ease( (t - (_cover.IsValid() ? .082f : .036f)) / .109f );
		int count = fresh ? capacity : gun.Rounds + (tail > 0f ? 1 : 0);
		for ( int i = 0; i < _rounds.Length; ++i )
		{
			float offset = i - u + pull * _in.Length;
			if ( u >= 1f ) offset += 1f;
			Place( _rounds, _in, i, i >= count || pull >= 1f ? -1f : offset, true );
			if ( !fresh && pull > .28f && i >= _discard && _rounds[i].IsValid() && _rounds[i].Enabled )
			{
				gun.DiscardLink( _rounds[i], _type < 3 ? 1f : -1f );
				_discard = i + 1;
			}
			if ( i < _discard && !fresh && _rounds[i].IsValid() ) _rounds[i].Enabled = false;
		}
		// Disintegrating M2 belt. Launch one loose link, never draw a continuous strip.
		bool ejected = _linkShot != gun.FiredAt && age >= 0f && age < .32f;
		_linkShot = gun.FiredAt;
		if ( _type == 0 )
		{
			if ( ejected && gun.Rounds < capacity )
			{
				Place( _empty, _out, 0, 1.15f, false );
				gun.DiscardLink( _empty[0], -1f );
				_empty[0].Enabled = false;
			}
			return;
		}
		float spent = capacity - gun.Rounds;
		// Limited length returning belt, with the loose end following the feed step.
		if ( _type == 5 && spent > 0f ) spent = 1f + (spent - 1f) % 25f;
		float strip = Ease( (t - .045f) / .19f );
		for ( int i = 0; i < _empty.Length; ++i )
		{
			var offset = i - tail + strip * _out.Length;
			Place( _empty, _out, i, strip >= 1f || i >= spent ? -1f : offset, false );
		}
	}
	private static float Ease( float t )
	{
		t = MathX.Clamp( t, 0f, 1f );
		return t*t*(3f-2f*t);
	}
}
