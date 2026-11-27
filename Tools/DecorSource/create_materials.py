"""Reproducible original seamless PBR maps. No third-party textures or trademarks."""
import json
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/Decor/Textures'
OUT.mkdir(parents=True,exist_ok=True)
N=512
yy,xx=np.mgrid[0:N,0:N]/N
rng=np.random.default_rng(92023)

def noise():
    a=np.zeros((N,N))
    # Periodic stochastic value noise. Sin(X)*cos(Y) would produce visible plaid
    # on broad bread/cloth surfaces rather than naturally irregular variation.
    for frequency,weight in [(4,.48),(8,.23),(16,.13),(32,.08),(64,.04)]:
        grid=rng.uniform(-1,1,(frequency,frequency))
        gx=xx*frequency;gy=yy*frequency
        ix=gx.astype(int);iy=gy.astype(int)
        tx=gx-ix;ty=gy-iy
        tx=tx*tx*(3-2*tx);ty=ty*ty*(3-2*ty)
        v0=grid[iy,ix]*(1-tx)+grid[iy,(ix+1)%frequency]*tx
        v1=grid[(iy+1)%frequency,ix]*(1-tx)+grid[(iy+1)%frequency,(ix+1)%frequency]*tx
        a += weight*(v0*(1-ty)+v1*ty)
    return a

PALETTE = {
 'ceramic':('#ddd8ca',0,.24,'fine'), 'ceramic_dark':('#253d3d',0,.23,'fine'),
 'steel':('#a5acb1',.95,.26,'brushed'), 'aluminium':('#a9adb0',.88,.34,'brushed'),
 'brass':('#b89a50',.86,.27,'brushed'), 'copper':('#b47149',.92,.3,'brushed'),
 'rubber':('#272a2b',0,.82,'grain'), 'graphite':('#31383b',.12,.43,'fine'),
 'plastic_ivory':('#d9d6cc',0,.39,'fine'), 'glass':('#c6dedb',0,.12,'glass'),
 'amber_glass':('#926133',0,.16,'glass'), 'linen':('#aaa592',0,.92,'weave'),
 'cotton':('#e4dece',0,.94,'weave'), 'felt':('#404b52',0,.98,'weave'),
 'leather':('#8b6045',0,.64,'leather'), 'paper':('#e7e1cd',0,.88,'paper'),
 'kraft':('#ae8760',0,.95,'paper'), 'oak':('#ad8960',0,.59,'wood'),
 'walnut':('#644937',0,.51,'wood'), 'foliage':('#43683b',0,.67,'leaf'),
 'foliage_light':('#739251',0,.64,'leaf'), 'foliage_dark':('#344c2b',0,.76,'leaf'),
 'soil':('#413428',0,1,'grain'), 'terracotta':('#b67956',0,.88,'grain'),
 'red':('#a9493d',0,.48,'fine'), 'blue':('#476875',0,.55,'fine'),
 'green':('#577366',0,.52,'fine'), 'teal':('#37716d',0,.44,'fine'),
 'orange':('#ce9148',0,.49,'fine'), 'screen':('#122832',.18,.19,'screen'),
 'print_white':('#e3e4dd',0,.62,'fine'), 'pcb':('#315e47',.05,.58,'fine'),
 'bread':('#ba8950',0,.88,'bread'), 'apple_red':('#a83c32',0,.34,'fruit'),
 'apple_green':('#94a45a',0,.38,'fruit'), 'banana':('#dfc268',0,.66,'fruit'),
 'rose':('#be847f',0,.87,'leaf'), 'wax':('#e1cd9f',0,.47,'fine'),
 'linen_blue':('#516f79',0,.94,'weave'), 'linen_olive':('#78816a',0,.95,'weave'),
 'linen_terracotta':('#ac7862',0,.94,'weave'), 'leather_ivory':('#d5cdbb',0,.65,'leather'),
 'thread_teal':('#36746f',0,.94,'weave'), 'basketball':('#b98042',0,.92,'leather'),
 'bread_crumb':('#cda775',0,.95,'bread'),
}
manifest={'version':1,'provenance':'Original procedural material maps authored for NEOSPACE; reproducible source in create_materials.py. No third-party media.','materials':{}}
for key,(hexcolor,metal,rough,kind) in PALETTE.items():
    base=np.array([int(hexcolor[i:i+2],16)/255 for i in (1,3,5)])
    n=noise(); micro=rng.uniform(-1,1,(N,N)); h=n*.08+micro*.05
    if kind=='weave':
        warp=np.cos(xx*2*np.pi*128); weft=np.cos(yy*2*np.pi*128)
        h=.28*(warp+weft)+.1*warp*weft+n*.2
    elif kind=='wood':
        flow=xx*16 + .12*np.sin(yy*2*np.pi)+.03*np.sin(yy*10*np.pi)
        h=.16*np.sin(flow*2*np.pi)+.035*np.sin(flow*8*np.pi)+n*.10
    elif kind=='brushed': h=.07*np.sin(yy*2*np.pi*240)+n*.04
    elif kind=='leather': h=np.abs(np.sin(xx*190*np.pi+n*9)*np.sin(yy*176*np.pi+n*7))*.5+n*.1
    elif kind=='leaf': h=.14*np.cos(yy*64*np.pi+np.abs(xx-.5)*80)+n*.12
    elif kind=='grain': h=n*.45+micro*.2
    elif kind=='paper': h=n*.12+micro*.1
    elif kind=='bread': h=n*.65+np.maximum(micro-.8,0)*1.3
    elif kind=='fruit': h=n*.1+micro*.07
    elif kind in ('glass','screen'): h=n*.002
    variation={'wood':.12,'bread':.26,'leaf':.14,'weave':.035,'leather':.11,'grain':.13}.get(kind,.022)
    rgb=np.clip(base[None,None,:]*(1+h[:,:,None]*variation*3),0,1)
    Image.fromarray(np.uint8(rgb*255),'RGB').save(OUT/(key+'_BaseColor.png'))
    dx=(np.roll(h,-1,axis=1)-np.roll(h,1,axis=1))*.24
    dy=(np.roll(h,-1,axis=0)-np.roll(h,1,axis=0))*.24
    normal=np.stack([-dx,-dy,np.ones_like(h)],axis=2)
    normal/=np.linalg.norm(normal,axis=2)[:,:,None]
    Image.fromarray(np.uint8((normal*.5+.5)*255),'RGB').save(OUT/(key+'_Normal.png'))
    r=np.clip(rough+h*.06,0,1)
    Image.fromarray(np.uint8(r*255),'L').save(OUT/(key+'_Roughness.png'))
    packed=np.stack([np.ones_like(h)*metal,np.ones_like(h),np.zeros_like(h),1-r],axis=2)
    Image.fromarray(np.uint8(packed*255),'RGBA').save(OUT/(key+'_MetallicSmoothness.png'))
    manifest['materials'][key]={'color':base.tolist(),'metallic':metal,'roughness':rough,'alpha':.3 if kind=='glass' else 1,'kind':kind,'doubleSided':kind in ('glass','leaf')}
manifest['materialList']=[dict(name=key,**value) for key,value in manifest['materials'].items()]
(ROOT/'Tools/DecorSource/materials.json').write_text(json.dumps(manifest,indent=2),encoding='utf-8')
print('Created',len(PALETTE),'shared PBR sets at',OUT)
