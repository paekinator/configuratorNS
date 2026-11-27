"""Check the installed collection and write its maintainable delivery checklist."""
import json
from pathlib import Path

root=Path(__file__).resolve().parents[2]
catalogue=json.loads((root/'Assets/Resources/Decor/decor-catalogue.json').read_text(encoding='utf-8-sig'))
reports=[json.loads(p.read_text(encoding='utf-8')) for p in sorted((root/'Tools/DecorSource/BuildReports').glob('*.json'))]
entries=catalogue['Entries']
assert len(entries)==94 and len({e['Id'] for e in entries})==94
assert {e['ChecklistNumber'] for e in entries}==set(range(1,95))
items=[]
for entry in entries:
    forms=[r for r in reports if r['id']==entry['Id']]
    assert {r['variant'] for r in forms}=={'default'}|{v['Id'] for v in entry['Variants']},entry['Id']
    prefab='Assets/Resources/'+entry['PrefabResourcePath']+'.prefab'
    thumbnail='Assets/Resources/'+entry['ThumbnailResourcePath']+'.png'
    assert entry['Ready'] and (root/prefab).is_file() and (root/thumbnail).is_file(),entry['Id']
    for form in forms:
        assert (root/form['model']).is_file() and (root/form['source']).is_file(),form['source']
        assert 0<form['triangles'][0]<=60000,form['model']
        for material in form['materials']:
            assert (root/'Assets/Decor/Materials'/(material+'.mat')).is_file(),material
    items.append({'ChecklistNumber':entry['ChecklistNumber'],'AssetId':entry['Id'],'Name':entry['Name'],
        'Category':entry['Category'],'Status':'Ready','SizeMm':entry['SizeMm'],'Placement':entry['Placement'],
        'Prefab':prefab,'Thumbnail':thumbnail,'Variants':entry['Variants'],'Models':forms,
        'Checks':['editable source reopens with texture references','Unity prefab/material/thumbnail validation',
            'front/back/underside visual review','stable identifier and editable save/reopen runtime checks']})
inventory={'InventorySource':'NEOSPACE_Configurator_Asset_Checklist.pdf / Contextual Assets V3',
    'RequiredCount':94,'ReadyCount':len(items),'MissingCount':0,'Missing':[],
    'ModelForms':len(reports),'AdditionalVariants':sum(len(e['Variants']) for e in entries),
    'Materials':len(list((root/'Assets/Decor/Materials').glob('*.mat'))),'TextureMaps':len(list((root/'Assets/Decor/Textures').glob('*.png'))),
    'Limits':['Original procedural models and PBR textures; not photogrammetry or scanned surfaces.',
        'URP alpha glass does not simulate optical refraction or caustics.',
        'Editor rendering observations do not certify standalone Windows, WebGL or mobile device performance.'],
    'Items':items}
for relative in ['projects/configurator/validation/decor/asset-inventory.json','projects/configurator/validation/decor-collection/inventory.json']:
    target=root/relative;target.parent.mkdir(parents=True,exist_ok=True)
    target.write_text(json.dumps(inventory,indent=2),encoding='utf-8')
print(json.dumps({key:inventory[key] for key in ['RequiredCount','ReadyCount','MissingCount','ModelForms','AdditionalVariants','Materials','TextureMaps']}))
