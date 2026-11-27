"""Blender batch verification that every editable source reopens with its maps."""
import bpy
import json
from pathlib import Path

root=Path(__file__).resolve().parents[2]
reports=[]
errors=[]
for path in sorted((root/'Tools/DecorSource/BuildReports').glob('*.json')):
    model=json.loads(path.read_text(encoding='utf-8'))
    source=root/model['source']
    bpy.ops.wm.open_mainfile(filepath=str(source),load_ui=False)
    missing=[]
    for image in bpy.data.images:
        if image.source=='FILE' and image.filepath and not image.packed_file:
            target=Path(bpy.path.abspath(image.filepath))
            if not target.is_file():missing.append(str(target))
    objects=[obj for obj in bpy.context.scene.objects if obj.type in ('MESH','CURVE','FONT')]
    if missing or not objects or bpy.context.scene.get('stable_asset_id')!=model['id']:
        errors.append({'source':model['source'],'missing':missing,'geometryObjects':len(objects)})
    reports.append({'source':model['source'],'id':model['id'],'variant':model['variant'],'objects':len(objects),'externalMapsResolved':not missing})
out=root/'projects/configurator/validation/decor-collection'
out.mkdir(parents=True,exist_ok=True)
(out/'editable-source-validation.json').write_text(json.dumps({'checked':len(reports),'errors':errors,'sources':reports},indent=2),encoding='utf-8')
print('DECOR_SOURCES_VALIDATED',len(reports),'errors',len(errors),flush=True)
if errors:raise RuntimeError(str(errors))
