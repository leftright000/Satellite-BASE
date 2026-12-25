"""Satellite BASE Content API 1.0. Python 3.10+, no third-party dependencies."""
import argparse
import json
import math
from pathlib import Path
import re
import sys
import uuid

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
BASE = 'satellite_fire_support'
PACKS = [BASE, 'st_armor', 'st_artillery', 'st_bombs', 'st_drones', 'st_helicopters', 'st_machineguns']
API = '1.0'
TEMPLATES = {
    'fighter': (BASE, 'fighter1'), 'bomber': (BASE, 'bomber'),
    'helicopter': (BASE, 'ka50'), 'transport-helicopter': (BASE, 'ka27m'),
    'tank': ('st_armor', 'abrams'), 'armored-vehicle': ('st_armor', 't34'),
    'machine-gun': (BASE, 'satellite_ground_dshk'), 'anti-aircraft': (BASE, 'satellite_ground_aa'),
    'artillery': (BASE, 'satellite_ground_d30'), 'mortar': (BASE, 'satellite_ground_mortar'),
    'bomb': (BASE, 'satellite_bomb'), 'drone': ('st_drones', 'atlas'), 'fpv': ('st_drones', 'dart')
}
ALIASES = {'SatelliteArmor':'StTrackedVehicle', 'SatelliteRemoteDrone':'StRemoteVehicle', 'ArmorCrewSeat':'StTrackedSeat'}
# Editor controls include socket coordinates in the same units as the source prefab.
FIELDS = {
    'AircraftController': 'CruiseLimit EnginePitch ProfileHullDurability ProfileMass ProfileGearHeight ProfileThrustAcceleration ProfileSeatCount',
    'AircraftDamageSystem': 'EngineCount EngineSpacing WingArm TailArm JointStrength WingMassFraction TailMassFraction',
    'AircraftAbilitySystem': 'LoadoutProfile',
    'StTrackedVehicle': 'RoadSpeed Integrity Slew Steering Arc WeaponSet Muzzle MotorSound ShotSound TrackSound TraverseSound',
    'StRemoteVehicle': 'SpeedLimit BatterySeconds SignalRange Durability Clearance MotorSound',
    'SatelliteGroundWeapon': 'CycleRpm ServiceTime BoxCapacity ElevationLimit TravelLimit Muzzle Sight EjectionPort ReportSound Mechanism',
    'SatelliteMunition': 'CallType'
}
LIMITS = {
    'EngineCount':(1,4),'EngineSpacing':(1,1800),'WingArm':(2,1800),'TailArm':(2,2200),
    'JointStrength':(.25,4),'WingMassFraction':(.01,.22),'TailMassFraction':(.01,.18),
    'ProfileMass':(100,200000), 'ProfileHullDurability':(50,50000), 'ProfileGearHeight':(1,400),
    'ProfileThrustAcceleration':(1,10000), 'ProfileSeatCount':(1,16), 'CruiseLimit':(100,5000),
    'EnginePitch':(.5,2),'SpeedLimit':(100,2800),'BatterySeconds':(10,600),'SignalRange':(500,24000),
    'Durability':(1,1000),'WeaponSet':(0,3),'CycleRpm':(30,1200),'ServiceTime':(.35,30),
    'BoxCapacity':(1,500),'RoadSpeed':(1,200),'Integrity':(1,50000),'Clearance':(0,500),
    'Slew':(.01,360),'Steering':(.01,360),'Arc':(1,360),'ElevationLimit':(1,85),'TravelLimit':(1,180)
}
REQUIRED = {
    'AircraftController': ['SeatPosition','EyePosition','EntryPoint'],
    'SatelliteGroundWeapon': ['Traverse','Cradle','Muzzle','SeatPosition','EyePosition'],
    'StTrackedVehicle': ['Traverse','Cradle','Barrel','Wheels','Radii','Muzzle','SeatPosition','EyePosition'],
    'StRemoteVehicle': ['Airframe','Callsign'], 'SatelliteMunition':['CallType']
}
def read(p):
    data = Path(p).read_bytes()
    try: return json.loads(data.decode('utf-8-sig'))
    except UnicodeDecodeError: return json.loads(data.decode('cp1252'))

def write(p, data):
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False)+'\n',encoding='utf-8')

def asset(root, rel):
    if not isinstance(rel,str) or not re.fullmatch(r'[\w ./+-]+',rel) or '..' in rel or rel.startswith('/'):
        raise ValueError(f'Invalid resource path {rel!r}')
    out = (root/rel).resolve()
    if not out.is_relative_to(root.resolve()): raise ValueError(f'Outside Assets: {rel}')
    return out

def ident(text):
    if not re.fullmatch('[a-z][a-z0-9_]{2,47}', text) or text in PACKS+['st_remote','st_arsenal','entity','scripts','models','aircraft','data','ui']:
        raise ValueError('Use a unique lowercase ID, 3-48 characters, letters, digits and underscore.')
    return text

def walk(x):
    if isinstance(x,dict):
        yield x
        for v in x.values(): yield from walk(v)
    elif isinstance(x,list):
        for v in x: yield from walk(v)

def nodes(root, prefix=''):
    name = prefix+root.get('Name','?')
    yield name,root
    for i,child in enumerate(root.get('Children',[])): yield from nodes(child,name+'/'+str(i)+':')

def template(key):
    proj,stem = TEMPLATES[key]
    base = ROOT/proj/'Assets'
    if (HERE/'templates'/(key+'.json')).is_file():
        card,data=read(HERE/'templates'/(key+'.json'))
    else:
        f, = base.rglob(stem+'.sent')
        card = read(f)
        data = read(asset(base,card['Prefab']))
    remap = {d['__guid']:str(uuid.uuid4()) for d in walk(data) if '__guid' in d}
    data = json.loads(re.sub(r'[0-9a-fA-F-]{36}',lambda m:remap.get(m[0],m[0]),json.dumps(data)))
    for c in walk(data):
        if '__type' in c: c['__type']=ALIASES.get(c['__type'],c['__type'])
    if key=='transport-helicopter': component(data,'AircraftAbilitySystem')['LoadoutProfile']='transport'
    if key=='armored-vehicle':
        # A tracked, light-duty profile, using the tank's existing complete running gear.
        component(data,'StTrackedVehicle').update(Integrity=760,RoadSpeed=62)
    return card,data

def component(data, typ):
    return next(c for c in data['RootObject']['Components'] if c['__type']==typ)

def editable(data):
    for c in data['RootObject']['Components']:
        for name in FIELDS.get(c['__type'],'').split():
            yield name,c

def models(data):
    for name,obj in nodes(data['RootObject']):
        for i,c in enumerate(obj.get('Components',[])):
            if c.get('Model') and 'Renderer' in c['__type']: yield f'{name} [{i}]',c

def value(k,v):
    if k in ['Muzzle','Sight','EjectionPort']:
        vec = [float(x) for x in str(v).split(',')]
        if len(vec)!=3 or not all(math.isfinite(x) for x in vec): raise ValueError(k+' needs x,y,z')
        return ','.join(str(x) for x in vec)
    if k=='LoadoutProfile' and v not in ['default','transport','utility','attack']: raise ValueError('Invalid loadout')
    if k=='Mechanism' and v not in 'custom m1919 maxim pkm vickers field how155 bl8 pak40 zis3'.split(): raise ValueError('Invalid mechanism')
    if k=='CallType':
        if int(v) not in [3,5,6,*range(10,24)]: raise ValueError('Unknown bomb profile')
        return int(v)
    if k in LIMITS:
        lo,hi=LIMITS[k]
        x=float(v)
        if not lo<=x<=hi: raise ValueError(f'{k} must be {lo}-{hi}')
        if k in ('WeaponSet','BoxCapacity','ProfileSeatCount','EngineCount'):
            if not x.is_integer(): raise ValueError(f'{k} must be an integer')
            return int(x)
        return x
    return str(v)

def create(folder,key,pack,title,author,options=None,swaps=None,category='',item='',description=''):
    """Only add a new item, never replace an existing asset or project."""
    ident(pack)
    item=ident(item or key.replace('-','_'))
    if not title.strip() or not author.strip(): raise ValueError('Title and author are required')
    folder=Path(folder).resolve()
    if any(p.name.lower()=='assets' and any(p.parent.glob('*.sbproj')) for p in (folder,*folder.parents)):
        raise ValueError('Create a separate project outside Assets')
    a=folder/'Assets'
    conf=folder/(pack+'.sbproj')
    catalog='data/st_base/'+pack+'.json'
    filename=pack+'/'+item
    catalog_path=asset(a,catalog)
    if not a.resolve().is_relative_to(folder) or conf.is_symlink(): raise ValueError('Project links outside the target folder')
    if conf.exists():
        cfg=read(conf)
        meta=read(catalog_path)
        if cfg.get('Ident')!=pack or cfg.get('Type')!='addon' or meta.get('Id')!=pack or meta.get('Api')!=API or meta.get('Author')!=author:
            raise ValueError('Not the expected SDK project and author')
    else:
        if catalog_path.exists() or (folder.exists() and any(folder.glob('*.sbproj'))): raise ValueError('Another project or catalog exists here')
        cfg={'Title':title+' [ST BASE]','Type':'addon','Org':'local','Ident':pack,'Schema':1,
             'IncludeSourceFiles':True,'Resources':catalog,'PublishUsedAssetsOnly':False,
             'PackageReferences':['local.'+BASE],'Metadata':{'ParentPackage':'facepunch.sandbox','WorkshopTags':[]}}
        meta={'Api':API,'Id':pack,'Name':cfg['Title'],'Author':author}
    if any(asset(a,filename+ext).exists() for ext in ('.sent','.prefab')) or 'Card.'+item in meta:
        raise ValueError('Choose a new item ID. This one already exists.')
    card,data=template(key)
    fields=dict(editable(data))
    for k,v in (options or {}).items():
        if k not in fields: raise ValueError('Unknown setting '+k)
        fields[k][k]=value(k,v)
    mdl=list(models(data))
    for idx,rel in (swaps or {}).items():
        if not 0<=int(idx)<len(mdl): raise ValueError('No such renderer')
        if not rel.endswith('.vmdl') or not asset(a,rel).is_file(): raise ValueError('Model must already exist inside this project Assets folder')
        mdl[int(idx)][1]['Model']=rel
    data['RootObject']['Name']=title
    for c in data['RootObject']['Components']:
        for k in ['TooltipTitle','Callsign','DisplayName']:
            if k in c or (k=='DisplayName' and c['__type']=='AircraftController'): c[k]=title
    if category:
        if not category.startswith('Satellite Fire Support/') or not category.split('/')[-1].strip(): raise ValueError('Invalid category')
        card['Category']=category
    card.update(Prefab=filename+'.prefab',Title=title,Developer=False,Description=description or card.get('Description',''))
    proj,_=TEMPLATES[key]
    # Source meshes stay with their owner. Only reference packs whose resources are actually used.
    if proj!=BASE and any('st_armor/' in str(v) or 'st_remote/' in str(v) for d in walk(data) for v in d.values() if isinstance(v,str)):
        if 'local.'+proj not in cfg['PackageReferences']: cfg['PackageReferences'].append('local.'+proj)
    meta['Card.'+item]=filename+'.sent'
    if len((json.dumps(meta,ensure_ascii=False,indent=2)+'\n').encode('utf-8'))>65536:
        raise ValueError('Catalog exceeds 64 KiB. Use a second pack.')
    write(a/card['Prefab'],data)
    write(a/(filename+'.sent'),card)
    write(catalog_path,meta)
    write(conf,cfg)
    return conf

def audit(projects):
    errors=[]; warnings=[]; seen={}; ids={}; total=0; types={}
    def error(p,text): errors.append(f'{p} - {text}')
    configs={}
    for folder in projects:
        folder=Path(folder).resolve()
        try:
            cfgfile,=folder.glob('*.sbproj')
            cfg=read(cfgfile)
            if cfg['Ident'] in configs: error(folder,'duplicate project ID')
            configs[cfg['Ident']]=(folder,cfg)
        except Exception as e: error(folder,str(e))
    for name,(folder,cfg) in configs.items():
        a=folder/'Assets'
        roots=[a]
        indexed=set()
        bundled=(HERE/'assets.json').is_file()
        if bundled: manifests=read(HERE/'assets.json')
        deps=cfg.get('PackageReferences') or []
        if name!=BASE and 'local.'+BASE not in deps: error(folder,'missing Satellite BASE dependency')
        for dep in deps:
            slug=dep.removeprefix('local.')
            if bundled and slug in manifests: indexed.update(manifests[slug])
            elif slug in configs: roots.append(configs[slug][0]/'Assets')
            elif (ROOT/slug/'Assets').is_dir(): roots.append(ROOT/slug/'Assets')
            else: warnings.append(f'{name} - external dependency {dep}')
        declared=set()
        for mf in (a/'data/st_base').glob('*.json'):
            try:
                meta=read(mf)
                if not all(isinstance(v,str) for v in meta.values()): error(mf,'catalog values must be strings')
                if mf.stat().st_size>65536 or meta['Id']!=mf.stem or meta['Api']!=API: error(mf,'invalid manifest or API')
                if mf.stem in ids: error(mf,'catalog ID collision')
                ids[mf.stem]=name
                if mf.relative_to(a).as_posix() not in cfg.get('Resources','').splitlines(): error(mf,'missing Resources entry')
                for k,v in meta.items():
                    if not k.startswith('Card.'): continue
                    if len(k)==5: error(mf,'empty card ID')
                    if v.lower() in declared: error(mf,'duplicate '+v)
                    declared.add(v.lower())
                    if not v.startswith((mf.stem+'/', 'entity/'+mf.stem+'/')) or not v.endswith('.sent') or not asset(a,v).is_file(): error(mf,'invalid '+v)
            except Exception as e: error(mf,str(e))
        for f in a.rglob('*.sent'):
            path=f.relative_to(a).as_posix().lower()
            try:
                card=read(f)
                if not card['Title'] or not card['Category'].startswith(('Satellite Fire Support/','Weapon/Satellite Fire Support')): error(f,'missing title or category')
                if path in seen: error(f,'card collides with '+seen[path])
                seen[path]=name
                if declared and path not in declared: warnings.append(path+' - native card outside catalog')
                data=read(asset(a,card['Prefab']))
                root=data['RootObject']; total+=1
                guids=[d['__guid'] for d in walk(root) if '__guid' in d]
                known=set(guids)
                if len(known)!=len(guids): error(path,'duplicate GUID')
                components=[c for _,node in nodes(root) for c in node.get('Components',[])]
                ct=[c['__type'] for c in components]
                if 'AircraftDamageSystem' in ct:
                    names=[n.get('Name','') for _,n in nodes(root)]
                    parts=['st_tail','st_wing_l','st_wing_r']
                    for anchor in parts+['st_engine_'+str(i) for i in range(1,5)]:
                        if names.count(anchor)>1:error(path,'duplicate anchor '+anchor)
                    if ('st_wing_l' in names)!=('st_wing_r' in names):error(path,'need both wing roots')
                    damaged=component(data,'AircraftDamageSystem')
                    if damaged.get('EngineCount') and any('st_engine_'+str(i) in names for i in range(int(damaged['EngineCount'])+1,5)):
                        error(path,'engine anchor exceeds EngineCount')
                if name not in PACKS and not any(ALIASES.get(k,k) in REQUIRED for k in ct):
                    warnings.append(path+' - no built-in vehicle or weapon controller')
                for d in components:
                    if d['__type']=='SatelliteGroundWeapon' and d.get('Kind') not in range(4):error(path,'invalid mount type')
                    if d['__type']=='AircraftAbilitySystem' and d.get('LoadoutProfile'):
                        try:value('LoadoutProfile',d['LoadoutProfile'])
                        except ValueError as ex:error(path,str(ex))
                for d in walk(root):
                    for ref in ('go','component_id'):
                        if d.get(ref) and isinstance(d[ref],str) and d[ref] not in known: error(path,'dangling '+ref+' '+d[ref])
                for c in components:
                    typ=ALIASES.get(c['__type'],c['__type'])
                    if typ in REQUIRED:
                        types[typ]=types.get(typ,0)+1
                        for field in REQUIRED[typ]:
                            if c.get(field) is None: error(path,'missing '+field)
                        if 'Sandbox.Rigidbody' not in ct or not any('Collider' in t for t in ct): error(path,'missing body or collider')
                        if typ=='StTrackedVehicle':
                            if not c.get('Wheels') or len(c['Wheels'])!=len(c['Radii']) or min(c['Radii'])<=0: error(path,'wheel rig')
                        if typ=='StRemoteVehicle' and not c.get('Rotors') and c.get('Kind',0)<4: error(path,'missing rotors')
                        if typ=='AircraftController' and not {'AircraftDamageSystem','AircraftAbilitySystem'}.issubset(ct): error(path,'missing aircraft components')
                    if typ in FIELDS:
                        for k in FIELDS[typ].split():
                            if k in c and c[k] and (k in LIMITS or k in ('Muzzle','Sight','EjectionPort','Mechanism')):
                                try: value(k,c[k])
                                except ValueError as ex: error(path,str(ex))
                    for key,v in c.items():
                        if isinstance(v,str) and v.endswith(('.vmdl','.vmat','.sound','.prefab')) and not v.startswith(('models/dev/','models/citizen/','materials/dev/')):
                            if v.lower() not in indexed and not any(asset(r,v).is_file() or asset(r,v+'_c').is_file() for r in roots):
                                if name not in PACKS or v.lower().startswith(('models/satellite','models/st_','st_','aircraft/','sounds/st_','sounds/satellite','entity/')) or v.startswith(name+'/'): error(path,'missing '+v)
                                else: warnings.append(path+' - verify mounted '+v)
            except Exception as e: error(f,str(e))
        if name not in PACKS:
            # Check ModelDoc source paths without running the game's compiler.
            for f in a.rglob('*.vmdl'):
                model=f.read_text(encoding='utf-8-sig',errors='replace')
                for ref in re.findall(r'(?:filename|global_default_material|to)\s*=\s*"([^"]+\.(?:vmat|fbx|obj|dmx|gltf|glb))"',model,re.I):
                    try:
                        if ref.lower() not in indexed and not any(asset(r,ref).is_file() or asset(r,ref+'_c').is_file() for r in roots):
                            error(f,'missing model input '+ref)
                    except ValueError as ex:error(f,str(ex))
            for f in a.rglob('*.vmat'):
                text=f.read_text(encoding='utf-8-sig',errors='replace')
                for ref in re.findall(r'Texture\w+\s+"([^"]+\.(?:png|tga|jpg|tif|exr))"',text,re.I):
                    try:
                        if ref.lower() not in indexed and not any(asset(r,ref).is_file() for r in roots):
                            warnings.append(f'{f} - verify mounted texture {ref}')
                    except ValueError as ex:error(f,str(ex))
    return {'projects':len(configs),'catalogs':len(ids),'cards':total,'profiles':types,'errors':sorted(set(errors)),'warnings':sorted(set(warnings))}

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    sub=parser.add_subparsers(dest='command',required=True)
    sub.add_parser('gui')
    ls=sub.add_parser('list'); ls.add_argument('key',nargs='?',choices=TEMPLATES)
    check=sub.add_parser('check');check.add_argument('projects',nargs='*',type=Path)
    p=sub.add_parser('create'); p.add_argument('key',choices=TEMPLATES);p.add_argument('folder',type=Path)
    for k in ['pack','title','author']: p.add_argument('--'+k,required=True)
    for k in ['category','item','description']: p.add_argument('--'+k,default='')
    for k in ['set','model']: p.add_argument('--'+k,action='append',default=[])
    args=parser.parse_args()
    if args.command=='gui':
        from creator import launch
        launch()
    elif args.command=='check':
        r=audit(args.projects or [ROOT/p for p in PACKS])
        print(json.dumps(r,indent=2,ensure_ascii=False));return int(bool(r['errors']))
    elif args.command=='list':
        if not args.key: print('\n'.join(TEMPLATES));return
        card,data=template(args.key)
        print(card['Category'])
        print('Settings:',', '.join(k for k,c in editable(data)))
        for i,(name,c) in enumerate(models(data)):print(i,name,c['Model'])
    else:
        kv=lambda opts:dict(pair.split('=',1) for pair in opts)
        print(create(args.folder,args.key,args.pack,args.title,args.author,kv(args.set),kv(args.model),args.category,args.item,args.description))
if __name__=='__main__':
    try: sys.exit(main())
    except (ValueError,OSError,KeyError) as err: sys.exit(str(err))

