"""Run with Blender --background --python build_collection.py -- [item numbers].

Each recipe remains editable, with separate named construction parts. Runtime FBX
contains consolidated, triangulated meshes at three detail levels. Sources use
metres, Z-up/-Y front; FBX export converts to Unity Y-up/+Z front.
"""
import bpy
import bmesh
import sys
import json
import math
import time
from pathlib import Path
from mathutils import Vector

SOURCE=Path(__file__).resolve().parent
ROOT=SOURCE.parents[1]
sys.path.insert(0,str(SOURCE))
MODELS=ROOT/'Assets/Decor/Models'
BLENDS=SOURCE/'Blends'
REPORTS=SOURCE/'BuildReports'
for folder in [MODELS,BLENDS,REPORTS]: folder.mkdir(parents=True,exist_ok=True)
catalogue=json.loads((ROOT/'Assets/Resources/Decor/decor-catalogue.json').read_text(encoding='utf-8-sig'))['Entries']

def bounds(objects):
    points=[o.matrix_world @ Vector(c) for o in objects for c in o.bound_box]
    return [min(p[a] for p in points) for a in range(3)],[max(p[a] for p in points) for a in range(3)]

def uv_project(obj,world=False):
    mesh=obj.data
    if 'AuthoredUV' in mesh.uv_layers:
        mesh.uv_layers.active=mesh.uv_layers['AuthoredUV']
        return
    # A physical 200mm tile keeps textile/wood density consistent between objects.
    layer=mesh.uv_layers.new(name='PBR_MetricUV') if not mesh.uv_layers else mesh.uv_layers.active
    for poly in mesh.polygons:
        normal=obj.matrix_world.to_3x3() @ poly.normal if world else poly.normal
        axis=max(range(3),key=lambda a:abs(normal[a]))
        aa,bb=((1,2),(0,2),(0,1))[axis]
        for loop in poly.loop_indices:
            p=mesh.vertices[mesh.loops[loop].vertex_index].co
            if world: p=obj.matrix_world @ p
            layer.data[loop].uv=(p[aa]*5,p[bb]*5)

def build(number,variant,module):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system='METRIC'
    bpy.context.scene.unit_settings.scale_length=1
    start=time.time()
    module.build(number,variant)
    objects=[o for o in bpy.context.scene.objects if o.type in ('MESH','CURVE','FONT','SURFACE')]
    if not objects: raise RuntimeError('Recipe produced no geometry')
    bpy.context.view_layer.update()
    low,high=bounds(objects)
    offset=Vector((-(low[0]+high[0])*.5,-(low[1]+high[1])*.5,-low[2]))
    for obj in objects:
        if obj.parent is None: obj.location+=offset
    entry=catalogue[number-1]
    slug=entry['Id'].split('.')[-1]
    stem=f'{number:02d}_{slug}__{variant}'
    scene=bpy.context.scene
    scene['inventory_number']=number
    scene['stable_asset_id']=entry['Id']
    scene['variant_id']='' if variant=='default' else variant
    scene['provenance']='Original editable NEOSPACE asset; parametric source accompanies this blend.'
    scene['axes']='Metres, Z-up, front -Y. FBX is Y-up, +Z front.'
    for obj in objects:
        if obj.type=='MESH': uv_project(obj,world=True)
    for image in bpy.data.images:
        if image.filepath: image.filepath=bpy.path.relpath(image.filepath,start=str(BLENDS))
    # Named editable parts and modifiers are kept in this source snapshot.
    bpy.ops.wm.save_as_mainfile(filepath=str(BLENDS/(stem+'.blend')),compress=True)
    bpy.ops.object.select_all(action='DESELECT')
    for obj in objects: obj.select_set(True)
    bpy.context.view_layer.objects.active=objects[0]
    bpy.ops.object.convert(target='MESH')
    objects=[o for o in bpy.context.selected_objects if o.type=='MESH']
    bpy.ops.object.transform_apply(location=True,rotation=True,scale=True)
    # Recalculate consistently outward before triangulation; preserve authored
    # smooth/flat faces and bevel split normals where the recipe supplies them.
    for obj in objects:
        bpy.context.view_layer.objects.active=obj
        bm=bmesh.new(); bm.from_mesh(obj.data)
        bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
        bm.to_mesh(obj.data); bm.free(); obj.data.update()
        uv_project(obj)
        # FBX/Unity sample UV0. Joining meshes with different layer names can
        # otherwise move AuthoredUV into a second channel and leave UV0 empty.
        active=obj.data.uv_layers.active
        for layer in list(obj.data.uv_layers):
            if layer!=active: obj.data.uv_layers.remove(layer)
        active.name='UVMap'
    bpy.context.view_layer.objects.active=objects[0]
    bpy.ops.object.join()
    model=bpy.context.object
    model.name='Model_LOD0'
    bpy.ops.object.material_slot_remove_unused()
    tri=model.modifiers.new('Runtime triangles','TRIANGULATE')
    tri.keep_custom_normals=True
    bpy.ops.object.modifier_apply(modifier=tri.name)
    # Fine lettering and stitching can create many subpixel faces. Keep source
    # detail editable, but bound the highest runtime level for dense scenes.
    if len(model.data.polygons)>60000:
        simplify=model.modifiers.new('Runtime detail budget','DECIMATE')
        simplify.ratio=60000/len(model.data.polygons)
        bpy.ops.object.modifier_apply(modifier=simplify.name)
    low,high=bounds([model])
    dimensions=[high[0]-low[0],high[2]-low[2],high[1]-low[1]]
    counts=[len(model.data.polygons)]
    for index,ratio in [(1,.52),(2,.22)]:
        obj=model.copy(); obj.data=model.data.copy(); bpy.context.collection.objects.link(obj)
        obj.name=f'Model_LOD{index}'
        bpy.context.view_layer.objects.active=obj
        dec=obj.modifiers.new('Distance simplification','DECIMATE'); dec.ratio=ratio
        bpy.ops.object.modifier_apply(modifier=dec.name)
        counts.append(sum(len(p.vertices)-2 for p in obj.data.polygons))
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.export_scene.fbx(filepath=str(MODELS/(stem+'.fbx')),use_selection=True,
        object_types={'MESH'},global_scale=1,apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y',
        use_space_transform=True,bake_space_transform=False,mesh_smooth_type='FACE',
        use_mesh_modifiers=True,add_leaf_bones=False,bake_anim=False,path_mode='STRIP')
    report={'number':number,'id':entry['Id'],'name':entry['Name'],'variant':variant,
            'model':'Assets/Decor/Models/'+stem+'.fbx','source':'Tools/DecorSource/Blends/'+stem+'.blend',
            'sizeMm':[round(x*1000,3) for x in dimensions], 'triangles':counts,
            'materials':[slot.material.name for slot in model.material_slots if slot.material],
            'seconds':round(time.time()-start,2)}
    (REPORTS/(stem+'.json')).write_text(json.dumps(report,indent=2),encoding='utf-8')
    print('DECOR_BUILT '+json.dumps(report),flush=True)

numbers=[int(x) for x in sys.argv[sys.argv.index('--')+1:]] if '--' in sys.argv else list(range(1,95))
failures=[]
for number in numbers:
    import importlib
    module=importlib.import_module('models_household' if number<=32 or number==87 else 'models_workshop' if 51<=number<=86 else 'models_electronics')
    variants=getattr(module,'VARIANTS',{}).get(number,[])
    if isinstance(variants,dict): variants=list(variants)
    for variant in ['default']+[v for v in variants if v!='default']:
        try: build(number,variant,module)
        except Exception as error:
            import traceback
            traceback.print_exc()
            failures.append({'number':number,'variant':variant,'error':str(error)})
            print('DECOR_FAILED',number,variant,str(error),flush=True)
if failures: print('DECOR_FAILURES '+json.dumps(failures),flush=True)
print('DECOR_BATCH_DONE',len(numbers),'families',len(failures),'failures',flush=True)
if failures: sys.exit(1)
