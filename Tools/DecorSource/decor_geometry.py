"""Shared original PBR material library for the NEOSPACE editable Blender sources.

Geometry recipes are independent modules. Blender uses the same maps and numerical
surface parameters as the Unity URP material builder. Metres; Z up; front -Y.
"""
import json
import re
from pathlib import Path
import bpy

ROOT = Path(__file__).resolve().parents[2]
TEXTURES = ROOT / 'Assets/Decor/Textures'
MANIFEST = ROOT / 'Tools/DecorSource/materials.json'

ALIASES = {
    'ceramic_ivory':'ceramic', 'white':'plastic_ivory', 'ivoryplastic':'plastic_ivory',
    'ivory_plastic':'plastic_ivory', 'ivory':'plastic_ivory', 'plastic':'plastic_ivory',
    'glass_amber':'amber_glass', 'amberglass':'amber_glass', 'wood':'oak',
    'fabric':'linen', 'fabricdark':'felt', 'fabric_dark':'felt', 'leaf':'foliage',
    'display':'screen', 'whiteprint':'print_white', 'emissive_white':'print_white',
    'solder':'steel', 'page_edges':'paper', 'stem':'foliage_dark',
    'black':'graphite', 'silver':'aluminium', 'dark':'graphite', 'gold':'brass',
    'fruit_green':'apple_green', 'fruit_red':'apple_red', 'fruit_yellow':'banana',
    'pink':'rose', 'cream':'cotton', 'navy':'blue', 'stainless':'steel',
    'linen_sand':'linen', 'linen_ivory':'cotton', 'thread_ivory':'cotton',
    'book_sage':'green', 'book_charcoal':'felt', 'metal_satin':'aluminium',
    'metal_dark':'graphite', 'glass_clear':'glass',
    'leather_tan':'leather', 'canvas_olive':'linen_olive', 'rubber_ivory':'plastic_ivory',
    'ceramic_sand':'ceramic', 'ceramic_white':'ceramic', 'ceramic_unglazed':'terracotta',
    'towel_ivory':'cotton', 'teddy_fabric':'linen', 'paper_kraft':'kraft',
    'paper_tissue':'paper', 'paper_edge':'paper', 'leaf_green':'foliage',
    'leaf_vein':'foliage_light', 'leaf_stem':'foliage_dark', 'petal_ivory':'cotton',
    'pollen':'banana', 'mattress_side':'linen', 'mattress_ivory':'cotton',
    'bread_crust':'bread', 'ink':'graphite', 'wood_oak':'oak', 'wood_walnut':'walnut',
    'fabric_charcoal':'felt',
}

def material(name):
    key = re.sub(r'[^a-z0-9_]', '_', str(name).lower())
    key = ALIASES.get(key, key)
    data = json.loads(MANIFEST.read_text(encoding='utf-8'))['materials']
    if key not in data:
        choices = [('metal','steel'), ('glass','glass'), ('cloth','cotton'),
                   ('fabric','linen'), ('leaf','foliage'), ('green','green'),
                   ('red','red'), ('blue','blue'), ('black','graphite'),
                   ('white','plastic_ivory'), ('brown','leather'), ('skin','leather'),
                   ('yellow','banana'), ('food','bread'), ('petal','rose')]
        original = key
        key = next((v for s,v in choices if s in key), 'graphite')
        print('MATERIAL_ALIAS', original, key, flush=True)
    name = 'NSD_' + key
    if name in bpy.data.materials: return bpy.data.materials[name]
    config = data[key]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = (*config['color'], config.get('alpha',1))
    bsdf = mat.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value = (*config['color'],1)
    bsdf.inputs['Metallic'].default_value = config['metallic']
    bsdf.inputs['Roughness'].default_value = config['roughness']
    bsdf.inputs['Alpha'].default_value = config.get('alpha',1)
    if config.get('alpha',1) < 1:
        bsdf.inputs['Transmission Weight'].default_value = .25
        bsdf.inputs['IOR'].default_value = 1.46
    for suffix, socket, color in [('BaseColor','Base Color','sRGB'),('Normal',None,'Non-Color'),('Roughness','Roughness','Non-Color')]:
        image = bpy.data.images.load(str(TEXTURES / (key+'_'+suffix+'.png')), check_existing=True)
        image.colorspace_settings.name = color
        tex = mat.node_tree.nodes.new('ShaderNodeTexImage'); tex.image = image
        if socket: mat.node_tree.links.new(tex.outputs['Color'],bsdf.inputs[socket])
        else:
            normal = mat.node_tree.nodes.new('ShaderNodeNormalMap')
            normal.inputs['Strength'].default_value = .45
            mat.node_tree.links.new(tex.outputs['Color'], normal.inputs['Color'])
            mat.node_tree.links.new(normal.outputs['Normal'], bsdf.inputs['Normal'])
    return mat
