"""Original NEOSPACE workshop, retail, laboratory and garden assets (51–86).

Construction sources: metres; Z up; front -Y; supporting surface Z=0.
These are individually constructed product meshes, not substituted proxies.
Materials are supplied by the collection's shared physically based palette.
"""
import math
import random
import bpy
from mathutils import Vector
import decor_geometry as G

PI = math.pi
VARIANTS = {59: ['esd'], 64: ['yarn'], 65: ['roll'], 69: ['open'], 81: ['500ml']}


def M(key):
    return G.material(key)


def finish(obj, name, material, bevel=0, smooth=True):
    obj.name = name
    if material:
        obj.data.materials.append(M(material))
    if obj.type == 'MESH':
        if smooth:
            for p in obj.data.polygons:
                p.use_smooth = True
        if bevel:
            mod = obj.modifiers.new('Manufactured edge radii', 'BEVEL')
            mod.width = bevel
            mod.segments = 3
        norm = obj.modifiers.new('Weighted corner normals', 'WEIGHTED_NORMAL')
        norm.keep_sharp = True
    return obj


def box(name, size, p, mat='graphite', r=.001, rot=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=p)
    ob = bpy.context.object
    ob.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if rot:
        ob.rotation_euler = rot
    return finish(ob, name, mat, min(r, min(size)/2.1))


def cyl(name, radius, depth, p, mat='steel', r=.0005, axis=None, top=None, n=48):
    bpy.ops.mesh.primitive_cone_add(vertices=n, radius1=radius, radius2=radius if top is None else top,
                                    depth=depth, end_fill_type='NGON', location=p)
    ob = bpy.context.object
    if axis:
        ob.rotation_euler = Vector(axis).to_track_quat('Z', 'Y').to_euler()
    return finish(ob, name, mat, r)


def ball(name, radii, p, mat, n=32, rings=20):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=n, ring_count=rings, radius=1, location=p)
    ob = bpy.context.object
    ob.scale = radii
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(ob, name, mat)


def mesh(name, verts, faces, mat, bevel=0, smooth=True):
    data = bpy.data.meshes.new(name)
    data.from_pydata(verts, [], faces)
    data.update()
    ob = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(ob)
    return finish(ob, name, mat, bevel, smooth)


def poly(name, outline, z, thick, mat='steel', bevel=.001):
    # Reflected left/right forgings must retain outward face orientation.
    area=sum(outline[i][0]*outline[(i+1)%len(outline)][1]-outline[(i+1)%len(outline)][0]*outline[i][1] for i in range(len(outline)))
    if area<0:
        outline=list(reversed(outline))
    n = len(outline)
    verts = [(x,y,z) for x,y in outline] + [(x,y,z+thick) for x,y in outline]
    faces = [tuple(reversed(range(n))), tuple(range(n,n*2))]
    faces += [(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)]
    return mesh(name,verts,faces,mat,bevel)


def pipe(name, points, radius, mat, cyclic=False, smooth=True, resolution=3):
    data = bpy.data.curves.new(name, 'CURVE')
    data.dimensions='3D'
    data.resolution_u=resolution
    data.bevel_depth=radius
    data.bevel_resolution=2
    data.use_fill_caps=True
    spl = data.splines.new('BEZIER' if smooth else 'POLY')
    if smooth:
        spl.bezier_points.add(len(points)-1)
        for bp,p in zip(spl.bezier_points,points):
            bp.co=p
            bp.handle_left_type='AUTO'
            bp.handle_right_type='AUTO'
    else:
        spl.points.add(len(points)-1)
        for bp,p in zip(spl.points,points):
            bp.co=(*p,1)
    spl.use_cyclic_u=cyclic
    ob=bpy.data.objects.new(name,data)
    bpy.context.collection.objects.link(ob)
    data.materials.append(M(mat))
    return ob


def lathe(name, profile, p=(0,0,0), mat='steel', n=64, axis=None):
    # Closed profiles produce a true hollow object, including the lip/underside.
    vs=[]
    for rad,z in profile:
        vs += [(rad*math.cos(i*2*PI/n),rad*math.sin(i*2*PI/n),z) for i in range(n)]
    fs=[]
    for j in range(len(profile)-1):
        for i in range(n):
            k=j*n+i; q=j*n+(i+1)%n
            fs.append((k,q,q+n,k+n))
    ob=mesh(name,vs,fs,mat)
    ob.location=p
    if axis:
        ob.rotation_euler=Vector(axis).to_track_quat('Z','Y').to_euler()
    return ob


def ring(name, ro, ri, h, p, mat='steel', n=64, axis=None):
    return lathe(name,[(ri,-h/2),(ro-.0004,-h/2),(ro,-h/2+.0004),(ro,h/2-.0004),
                       (ro-.0004,h/2),(ri,h/2),(ri,-h/2)],p,mat,n,axis)


def ellipse(name, rx, ry, p, radius, mat, n=48, plane='xy'):
    pts=[]
    for i in range(n):
        a=i*2*PI/n
        q=(rx*math.cos(a),ry*math.sin(a),0)
        if plane=='xz': q=(q[0],0,q[1])
        if plane=='yz': q=(0,q[0],q[1])
        pts.append(tuple(q[j]+p[j] for j in range(3)))
    return pipe(name,pts,radius,mat,True,False)


def label(text,p,size=.01,mat='white',front=False,rot=0,name=None):
    data=bpy.data.curves.new(name or ('Mark '+text),'FONT')
    data.body=text; data.align_x='CENTER'; data.size=size
    data.extrude=.000015; data.resolution_u=3
    ob=bpy.data.objects.new(name or ('Mark '+text),data)
    bpy.context.collection.objects.link(ob)
    ob.location=p
    ob.rotation_euler=(PI/2,0,rot) if front else (0,0,rot)
    data.materials.append(M(mat))
    return ob


def printed_patch(name, center, width, height, surface, mat, plane='top', offset=.00012):
    """A thin printed region following the product surface, without card corners."""
    n,m=12,10; vs=[]; fs=[]
    for j in range(m+1):
        for i in range(n+1):
            a=center[0]+(i/n-.5)*width; b=center[1]+(j/m-.5)*height
            d=surface(a,b)+offset
            vs.append((a,b,d) if plane=='top' else (a,d,b))
    for j in range(m):
        for i in range(n):
            k=j*(n+1)+i; f=(k,k+1,k+n+2,k+n+1)
            fs.append(tuple(reversed(f)) if plane=='back' else f)
    return mesh(name,vs,fs,mat)


def conform_print(obj,surface,plane='top',offset=.00018):
    """Curve fine lettering onto the same surface as its printed label."""
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True); bpy.context.view_layer.objects.active=obj
    bpy.ops.object.convert(target='MESH')
    obj=bpy.context.object
    bpy.context.view_layer.update()
    matrix=obj.matrix_world.copy(); inverse=matrix.inverted()
    for vertex in obj.data.vertices:
        p=matrix@vertex.co
        if plane=='top': p.z=surface(p.x,p.y)+offset
        else: p.y=surface(p.x,p.z)+offset
        vertex.co=inverse@p
    obj.data.update()
    return obj


def screw(p, radius=.0025, axis=None, mat='steel'):
    cyl('Recessed screw head',radius,.001,p,mat,.00015,axis)
    # A dark shallow slot remains legible after LOD reduction.
    if axis is None:
        box('Screw slot',(radius*1.45,.00045,.00016),(p[0],p[1],p[2]+.00052),'graphite',.0001)


def helix(name, radius, pitch, turns, p, wire, mat, axis='z', samples=20):
    pts=[]
    for i in range(int(turns*samples)+1):
        a=i/samples*2*PI
        xyz=(radius*math.cos(a),radius*math.sin(a),i/samples*pitch)
        if axis=='x': xyz=(xyz[2],xyz[0],xyz[1])
        if axis=='y': xyz=(xyz[0],xyz[2],xyz[1])
        pts.append(tuple(xyz[k]+p[k] for k in range(3)))
    return pipe(name,pts,wire,mat,False,False)


def feet(x,y,z=.003,r=.006):
    for xx in (-x,x):
        for yy in (-y,y):
            cyl('Nonslip foot',r,z*2,(xx,yy,z),'rubber',.0007)


def barcode(p,w=.035,h=.018,front=False):
    rng=random.Random(873)
    x=-w/2
    while x<w/2:
        bw=rng.choice([.00035,.0007,.00105])
        if front: box('Printed barcode',(bw,.00012,h),(p[0]+x,p[1],p[2]),'graphite',0)
        else: box('Printed barcode',(bw,h,.00012),(p[0]+x,p[1],p[2]),'graphite',0)
        x+=bw+rng.choice([.00035,.0007])


def loft(name, rings, mat='rubber', n=48):
    # Elliptical cross-sections (centre X,Y,Z, radius X,Y) for sculpted bodies.
    vs=[]
    for x,y,z,rx,ry in rings:
        vs.extend([(x+rx*math.cos(i*2*PI/n),y+ry*math.sin(i*2*PI/n),z) for i in range(n)])
    fs=[tuple(reversed(range(n)))]
    for k in range(len(rings)-1):
        fs.extend([(k*n+i,k*n+(i+1)%n,(k+1)*n+(i+1)%n,(k+1)*n+i) for i in range(n)])
    fs.append(tuple(range((len(rings)-1)*n,len(rings)*n)))
    return mesh(name,vs,fs,mat)


def spool(radius=.1,height=.07,filament='teal',core=.028):
    for z in (.003,height-.003):
        ring('Spool flange outer rim',radius,.083/ .1*radius,.006,(0,0,z),'graphite')
        ring('Spool centre bore',core+.010,core,.006,(0,0,z),'graphite')
        for j in range(8):
            a=j*PI/4
            q=box('Radial spool rib',(radius-core-.008,.009,.005),
                  ((radius+core)/2*math.cos(a),(radius+core)/2*math.sin(a),z),'graphite',.002)
            q.rotation_euler.z=a
    ring('Hollow spool core',core+.008,core,height-.007,(0,0,height/2),'graphite')
    ring('Wound continuous material',radius*.84,core+.008,height-.012,(0,0,height/2),filament)
    helix('Visible wound courses',radius*.842,.0025,(height-.014)/.0025,(0,0,.007),.00115,filament)
    label('MATERIAL / 1.75', (0,-radius*.67,height+.00015),radius*.071,'white')


def model51(v):
    spool()
    box('Filament identification label',(.055,.018,.0003),(0,.061,.0702),'paper',.001)
    label('PLA  •  1 KG',(0,.059,.0704),.005,'graphite')


def model52(v):
    # Deliberately designed finished spiral-vase sample, open to the interior.
    n=96; rows=48; vs=[]
    for inner in (False,True):
        for j in range(rows+1):
            z=.003+j*.117/rows
            envelope=.033+.010*math.sin(PI*j/rows)-.008*(j/rows)**4
            for i in range(n):
                a=i*2*PI/n
                rad=envelope+(.0017 if not inner else .0007)*math.sin(12*a-j/rows*4*PI)-( .0022 if inner else 0)
                vs.append((rad*math.cos(a),rad*math.sin(a),z))
    fs=[]; stride=(rows+1)*n
    for inner in range(2):
        for j in range(rows):
            for i in range(n):
                a=inner*stride+j*n+i; b=inner*stride+j*n+(i+1)%n
                f=(a,b,b+n,a+n)
                fs.append(tuple(reversed(f)) if inner else f)
    for i in range(n):
        j=(i+1)%n
        fs.append((rows*n+i,rows*n+j,stride+rows*n+j,stride+rows*n+i))
    mesh('Continuous helical print walls',vs,fs,'orange')
    cyl('Solid first layers',.034,.003,(0,0,.0015),'orange',.0007,n=96)


def model53(v):
    box('Ground stainless measuring beam',(.231,.014,.006),(0,.0,.006),'steel',.0005)
    box('Beam depth gauge',(.085,.003,.0015),(.096,.005,.003),'steel',.0002)
    # Fixed and sliding jaw blades are the actual distinctive caliper profile.
    outline=[(-.111,.007),(-.096,.007),(-.096,-.033),(-.101,-.039),(-.105,-.039),(-.105,-.009),(-.111,-.007)]
    poly('Fixed outside measuring jaw',outline,.001,.010,'steel',.0006)
    poly('Moving outside measuring jaw',[(x+.044,y) for x,y in outline],.001,.010,'steel',.0006)
    poly('Fixed inside jaw',[(-.111,0),(-.099,0),(-.099,.027),(-.107,.033),(-.111,.033)],.002,.007,'steel',.0005)
    poly('Moving inside jaw',[(-.073,0),(-.061,0),(-.061,.033),(-.065,.033),(-.073,.027)],.002,.007,'steel',.0005)
    box('Digital carriage',(.049,.031,.016),(-.058,.001,.016),'graphite',.003)
    box('LCD inset',(.032,.013,.001),(-.058,.005,.0245),'screen',.001)
    label('25.00',(-.058,.002,.0252),.008,'white')
    for x,word,mat in [(-.073,'ON','red'),(-.058,'ZERO','teal'),(-.043,'mm','steel')]:
        box('Function key',(.009,.004,.002),(x,-.009,.024),mat,.0007)
        label(word,(x,-.010,.0252),.0025,'white')
    cyl('Thumb roller',.0045,.015,(-.054,-.019,.011),'steel',.0005,axis=(1,0,0))
    cyl('Carriage locking screw',.003,.007,(-.056,.021,.014),'steel',.0005)
    for i in range(41):
        x=-.087+i*.005
        if -.085<x<-.031: continue
        box('Metric graduation',(.0003,.004 if i%2 else .006,.0001),(x,.002,.0091),'graphite',0)
        if i%4==0: label(str(i*5),(x,-.005,.0092),.003,'graphite')


def model54(v):
    cyl('Chrome vanadium blade',.003,.108,(0,-.034,.017),'steel',.0004,axis=(0,1,0))
    cyl('Handle ferrule',.008,.007,(0,.020,.017),'steel',.0006,axis=(0,1,0))
    ob=lathe('Ergonomic fluted handle',[(0,0),(.009,0),(.014,.009),(.017,.026),(.016,.065),(.013,.079),(0,.082)],(0,.024,.017),'teal',64,axis=(0,1,0))
    for i in range(6):
        a=i*PI/3
        pipe('Moulded rubber grip insert',[(.014*math.cos(a),.042,.017+.014*math.sin(a)),(.015*math.cos(a),.067,.017+.015*math.sin(a)),(.012*math.cos(a),.093,.017+.012*math.sin(a))],.0023,'rubber')
    # Cruciform tip has a relieved waist and four actual blades.
    cyl('Phillips tip shank',.0025,.012,(0,-.094,.017),'steel',.0001,axis=(0,1,0),top=.0011,n=24)
    box('Phillips fin A',(.0013,.009,.004),(0,-.095,.017),'steel',.0002)
    box('Phillips fin B',(.004,.009,.0013),(0,-.095,.017),'steel',.0002)
    label('PH2',(0,.059,.0344),.006,'white',rot=PI/2)


def model55(v):
    for s in (-1,1):
        outline=[(s*.002,-.021),(s*.013,-.018),(s*.013,-.071),(s*.005,-.090),(s*.002,-.090)]
        poly('Forged long nose jaw',outline,.004,.011,'steel',.001)
        poly('Crossed forged lever',[(s*.002,-.034),(s*.013,-.022),(-s*.026,.068),(-s*.036,.070),(-s*.027,.030)],.005+(s+1)*.0015,.009,'steel',.001)
        pipe('Tapered insulated handle',[(s*.014,.012,.012),(s*.025,.042,.012),(s*.029,.078,.012),(s*.026,.090,.012)],.0085,'teal')
        for j in range(6):
            y=.040+j*.007; cx=.025+(y-.042)/.036*.004
            pipe('Integrated handle grip transverse rib',[(s*(cx-.005),y,.0192),(s*cx,y,.0208),(s*(cx+.005),y,.0192)],.0005,'rubber')
        for j in range(9):
            box('Serrated jaw tooth',(.003,.001,.001),(s*.003,-.049-j*.0035,.014),'graphite',.0002)
    cyl('Hardened pivot',.012,.013,(0,-.016,.012),'steel',.001)
    screw((0,-.016,.019),.005)
    label('CR-V',(0,-.014,.0199),.0035,'graphite')


def model56(v):
    poly('Forged wrench shank',[(-.008,-.080),(.008,-.080),(.010,-.047),(.007,.052),(.012,.078),(-.012,.078),(-.007,.052),(-.010,-.047)],.001,.008,'steel',.002)
    # Open-end head uses one continuous concave silhouette, preserving the gap.
    poly('Open twelve millimetre jaw',[(-.010,-.067),(-.021,-.077),(-.023,-.093),(-.017,-.109),(-.010,-.111),(-.010,-.088),(.004,-.084),(.010,-.107),(.018,-.100),(.022,-.086),(.017,-.074),(.010,-.067)],.001,.009,'steel',.0015)
    ring('Box end with through opening',.018,.011,.011,(0,.084,.007),'steel',n=12)
    # A shallow inset in the shaft gives the rolled forging its familiar edge.
    box('Satin shaft panel',(.010,.097,.00025),(0,0,.0092),'aluminium',.002)
    label('12',(0,.052,.0096),.007,'graphite')
    label('CHROME VANADIUM',(0,-.015,.0096),.0032,'graphite',rot=PI/2)


def model57(v):
    box('Battery moulded lower pack',(.072,.098,.026),(0,.018,.016),'graphite',.005)
    box('Battery joint bead',(.073,.098,.002),(0,.018,.029),'rubber',.0008)
    box('Battery upper pack',(.069,.096,.016),(0,.018,.038),'teal',.005)
    for x in (-.037,.037):
        box('Battery release clip',(.003,.022,.013),(x,.014,.033),'rubber',.001)
    label('18V  /  4.0 Ah',(0,-.032,.015),.007,'white',True)
    loft('Contoured handle',[(0,.018,.041,.024,.026),(0,.025,.066,.020,.023),(0,.030,.106,.016,.024),(0,.018,.144,.024,.027),(0,.012,.158,.025,.028)],'rubber')
    for j in range(5):
        z=.070+j*.012
        if z<=.106:
            t=(z-.066)/.040; cy=.025+t*.005; rx=.020-t*.004; ry=.023+t*.001
        else:
            t=(z-.106)/.038; cy=.030-t*.012; rx=.016+t*.008; ry=.024+t*.003
        pts=[]
        for k in range(9):
            x=rx*(-.7+k*.175)
            pts.append((x,cy-ry*math.sqrt(1-(x/rx)**2)-.00035,z))
        pipe('Integrated grip traction rib',pts,.0008,'graphite',smooth=False)
    # Main motor shell is a turned housing with separate moulded sides.
    ob=lathe('Rounded motor shell',[(0,0),(.021,0),(.032,.008),(.034,.036),(.032,.075),(.027,.088),(0,.09)],(0,.059,.177),'teal',64,axis=(0,-1,0))
    box('Motor clamshell seam',(.001,.092,.058),(0,.014,.177),'rubber',.0004)
    for s in (-1,1):
        for j in range(6):
            box('Motor cooling slot',(.0018,.003,.019),(s*.032,.016+j*.006,.178),'graphite',.001)
        for yy in (-.012,.051): screw((s*.025,yy,.197),.002)
    cyl('Gearbox alloy nose',.027,.027,(0,-.043,.177),'aluminium',.0015,axis=(0,1,0))
    cyl('Torque clutch ring',.028,.020,(0,-.065,.177),'graphite',.001,axis=(0,1,0))
    for j in range(16):
        a=j*2*PI/16
        cyl('Clutch knurl',.0012,.018,(.028*math.cos(a),-.065,.177+.028*math.sin(a)),'rubber',.0002,axis=(0,1,0),n=12)
    cyl('Keyless chuck',.021,.037,(0,-.093,.177),'steel',.001,axis=(0,1,0),top=.015)
    cyl('Hex bit holder',.005,.023,(0,-.123,.177),'steel',.0003,axis=(0,1,0),n=6)
    cyl('Driver bit',.0026,.021,(0,-.145,.177),'steel',.00015,axis=(0,1,0),n=6)
    box('Variable speed trigger',(.022,.013,.024),(0,-.012,.132),'graphite',.003)
    box('Forward reverse slider',(.047,.010,.006),(0,-.010,.151),'graphite',.001)
    ball('Work light lens',(.006,.002,.004),(0,-.015,.066),'glass')
    box('Steel belt clip',(.003,.034,.020),(.037,.036,.053),'steel',.001)


def model58(v):
    for j in range(3):
        x=-.039+j*.032
        cyl('Machine screw shaft',.0025,.034,(x,-.012,.0045),'steel',.0001,axis=(0,1,0),n=32)
        helix('Machine screw thread',.0026,.0012,26,(x,-.027,.0045),.00045,'steel',axis='y',samples=12)
        cyl('Socket head',.0045,.005,(x,.007,.0045),'steel',.0004,axis=(0,1,0),n=32)
        cyl('Socket recess',.002,.0003,(x,.0097,.0045),'graphite',0,axis=(0,1,0),n=6)
        ring('Hex nut',.0057,.0027,.004,(x,.028,.002),'steel',n=6)
        ring('Flat washer',.007,.003,.0013,(x,.044,.00065),'steel',n=48)
    ring('Second stacked nut',.0057,.0027,.004,(-.007,.028,.006),'steel',n=6)


def model59(v):
    box('Self healing cutting mat',(.6,.45,.003),(0,0,.0015),'green' if v!='esd' else 'blue',.002)
    if v=='esd':
        box('Conductive perimeter seam',(.575,.002,.0001),(0,-.207,.0031),'white',0)
        label('STATIC DISSIPATIVE WORK SURFACE',(0,-.197,.0032),.010,'white')
        cyl('Earth bonding stud',.009,.002,(.275,.200,.004),'steel',.0005)
        pipe('Grounding lead',[(.275,.20,.004),(.30,.19,.006),(.32,.10,.004),(.30,.02,.004),(.28,-.02,.004)],.0015,'graphite')
        return
    for i in range(57):
        x=-.28+i*.01
        box('Vertical metric grid',(.00035 if i%5 else .0008,.40,.00008),(x,0,.0031),'paper',0)
        if i%5==0: label(str(i),(x,-.217,.0032),.006,'paper')
    for j in range(41):
        y=-.2+j*.01
        box('Horizontal metric grid',(.56,.00035 if j%5 else .0008,.00008),(0,y,.0031),'paper',0)
        if j%5==0: label(str(j),(-.290,y,.0032),.005,'paper')
    for angle in (30,45,60):
        a=math.radians(angle)
        pipe('Diagonal angle guide',[(-.26,-.18,.00325),(-.26+.30*math.cos(a),-.18+.30*math.sin(a),.00325)],.00045,'paper',smooth=False)
        label(str(angle)+'°',(-.26+.26*math.cos(a),-.18+.26*math.sin(a),.0033),.006,'paper')
    for r in (.02,.04,.06): ellipse('Circle cutting guide',r,r,(.19,.11,.0032),.0004,'paper')
    label('NEOSPACE  /  CUTTING MAT A2',(0,.209,.0032),.007,'paper')


def model60(v):
    feet(.061,.073,.003,.006)
    box('Soldering power station lower housing',(.142,.174,.071),(0,.010,.044),'graphite',.008)
    box('Upper powder coated case',(.14,.155,.035),(0,.019,.094),'teal',.006)
    box('Front face insert',(.121,.004,.057),(0,-.079,.055),'graphite',.004)
    box('Temperature display window',(.055,.001,.022),(-.026,-.0815,.068),'screen',.002)
    label('320 °C',(-.026,-.0822,.062),.009,'teal',True)
    cyl('Temperature encoder',.013,.009,(.039,-.085,.064),'aluminium',.001,axis=(0,1,0))
    cyl('Iron connector',.009,.008,(-.042,-.084,.039),'steel',.0005,axis=(0,1,0))
    box('Illuminated power switch',(.014,.003,.012),(.010,-.082,.038),'red',.001)
    for s in (-1,1):
        for j in range(9): box('Side vent slot',(.001,.004,.025),(s*.0705,-.035+j*.012,.075),'graphite',.0005)
    # Wire spring cradle lies diagonally above the station, with the iron inserted.
    box('Ceramic holder plinth',(.071,.092,.012),(.033,.018,.117),'ceramic',.005)
    start=Vector((.033,-.025,.135)); end=Vector((.033,.041,.187))
    axis=(end-start).normalized(); basis=Vector((1,0,0)); second=axis.cross(basis)
    pts=[]
    for i in range(181):
        t=i/180; a=t*2*PI*9
        p=start+(end-start)*t+.015*(basis*math.cos(a)+second*math.sin(a))
        pts.append(tuple(p))
    pipe('Heat resistant helical iron cradle',pts,.0014,'steel',smooth=False)
    cyl('Soldering handle',.011,.067,tuple(end+axis*.016),'rubber',.001,axis=axis)
    cyl('Heating element steel sleeve',.004,.062,tuple(start+axis*.009),'steel',.0003,axis=axis)
    cyl('Soldering copper tip',.003,.018,tuple(start-axis*.026),'copper',.0002,axis=axis,top=.0007)
    pipe('Flexible iron lead',[tuple(end+axis*.051),(.084,.085,.161),(.105,.022,.019),(.081,-.095,.008),(-.029,-.114,.009),(-.042,-.090,.039)],.0023,'rubber')
    label('SOLDER / 80 W',(0,-.010,.112),.008,'white')


def model61(v):
    box('Protective elastomer boot',(.09,.18,.034),(0,0,.017),'orange',.013)
    box('Instrument front case',(.077,.165,.025),(0,0,.030),'graphite',.010)
    box('LCD gasket',(.065,.045,.002),(0,.052,.043),'rubber',.002)
    box('LCD glass',(.056,.033,.001),(0,.052,.0445),'screen',.001)
    label('0.000',(0,.047,.0452),.014,'white')
    label('AUTO  DC V',(0,.066,.0452),.004,'white')
    cyl('Selector dial outer rim',.026,.003,(0,-.008,.044),'rubber',.0005)
    cyl('Rotary range selector',.019,.007,(0,-.008,.048),'graphite',.001)
    box('Raised selector paddle',(.013,.038,.006),(0,-.008,.053),'steel',.002,rot=(0,0,-.3))
    for j,t in enumerate(['OFF','V','mV','Ω','Hz','A','mA','μA']):
        a=.25+j*2*PI/9
        label(t,(.031*math.cos(a),-.009+.031*math.sin(a),.044),.004,'white')
    for j,c in enumerate(['teal','blue','graphite']):
        cyl('Function button',.005,.002,(-.022+j*.022,.023,.043),c,.0008)
    for x,c,txt in [(-.025,'red','10 A'),(0,'graphite','COM'),(.025,'red','V Ω')]:
        ring('Recessed lead socket',.006,.003,.002,(x,-.064,.043),c)
        label(txt,(x,-.078,.043),.004,'white')
    for x,c,y in [(-.070,'graphite',-.040),(.071,'red',.005)]:
        pipe('Insulated test lead',[(0 if c=='graphite' else .025,-.064,.045),(x*1.7,-.097,.004),(x*1.9,.020,.004),(x*1.4,.11,.004),(x,.07,.007)],.0018,c)
        cyl('Test probe grip',.0055,.066,(x,.035,.007),c,.001,axis=(0,1,0))
        cyl('Probe safety collar',.009,.003,(x,-.001,.007),c,.0005,axis=(0,1,0))
        cyl('Shrouded probe metal point',.0013,.027,(x,-.017,.007),'steel',.0001,axis=(0,1,0))


def model62(v):
    box('FR4 circuit substrate',(.10,.08,.0016),(0,0,.001),'green',.002)
    for x in (-.044,.044):
        for y in (-.034,.034): ring('Plated fixing eyelet',.0036,.0017,.00025,(x,y,.002),'brass')
    box('Microcontroller package',(.026,.027,.003),(0,0,.0035),'graphite',.0005)
    label('NS32',(0,-.001,.0052),.004,'paper')
    for side in (-1,1):
        for j in range(12):
            x=-.011+j*.002
            box('Tinned integrated circuit leg',(.001,.006,.00045),(x,side*.016,.0025),'steel',.0001)
            box('Tinned integrated circuit leg',(.006,.001,.00045),(side*.016,x,.0025),'steel',.0001)
    rng=random.Random(62)
    for side in (-1,1):
        for j in range(10):
            x=-.009+j*.002
            pipe('Copper signal track',[(x,side*.019,.002),(x,side*(.021+j*.0005),.002),(side*(.023+j*.0017),side*(.021+j*.0005),.002),(side*(.023+j*.0017),side*.028,.002)],.00019,'brass',smooth=False)
    for j in range(10):
        for x in (-.041,.041):
            box('Female header block',(.006,.004,.008),(x,-.021+j*.0045,.005),'graphite',.0003)
            cyl('Header contact cavity',.0008,.0003,(x,-.021+j*.0045,.0092),'brass',0,n=12)
    for p in [(-.022,.026),(.029,-.021),(-.024,-.021)]:
        cyl('Electrolytic capacitor',.005,.012,(p[0],p[1],.008),'graphite',.0008)
        cyl('Scored capacitor aluminium cap',.0046,.0003,(p[0],p[1],.0142),'aluminium',.0002)
        box('Pressure relief stamp',(.006,.0005,.00015),(p[0],p[1],.0144),'graphite',0)
    for j in range(5):
        box('SMD resistor ceramic',(.006,.0025,.0015),(-.027,-.009+j*.006,.003),'paper',.0003)
        for s in (-1,1): box('SMD solder termination',(.0012,.0026,.0016),(-.027+s*.0028,-.009+j*.006,.003),'steel',.0002)
    box('USB socket shielding',(.013,.017,.010),(.027,.031,.007),'steel',.001)
    box('USB socket opening',(.010,.001,.006),(.027,.040,.007),'graphite',.0004)
    box('USB insulated tongue',(.007,.0013,.0015),(.027,.0405,.006),'white',.0002)
    label('NS / DEVELOPMENT',(0,-.036,.0022),.003,'white')


def model63(v):
    for s in (-1,1):
        # Two independent blades with polished bevel strips and open finger loops.
        poly('Stainless scissor blade',[(s*.004,-.009),(s*.030,-.100),(s*.021,-.109),(-s*.006,-.024)],.005+(s+1)*.001,.002,'steel',.0005)
        poly('Polished cutting edge',[(s*.002,-.016),(s*.021,-.107),(s*.017,-.102),(-s*.004,-.024)],.007+(s+1)*.001,.0003,'aluminium',.0001)
        pipe('Scissor tang',[(s*.002,-.005,.007),(s*.014,.031,.007),(s*.028,.052,.007)],.004,'steel')
        ellipse('Overmoulded finger loop',.014 if s<0 else .019,.028,(s*.028,.057,.007),.005,'teal')
        ellipse('Finger loop soft inner lining',.010 if s<0 else .015,.024,(s*.028,.057,.007),.0014,'rubber')
    cyl('Scissors bearing pivot',.008,.009,(0,-.012,.007),'steel',.0005)
    screw((0,-.012,.012),.004)


def model64(v):
    if v=='yarn':
        ball('Soft skein volume',(.039,.049,.031),(0,0,.031),'thread_teal')
        for k in range(47):
            pts=[]
            for j in range(49):
                a=j*2*PI/48
                theta=k*2*PI/47+.17*math.sin(a*2)
                pts.append((.0395*math.sin(a)*math.cos(theta),.0495*math.cos(a),.031+.0315*math.sin(a)*math.sin(theta)))
            pipe('Visible continuous yarn winding',pts,.001,'thread_teal',cyclic=True,smooth=False)
        box('Skein paper belly band',(.036,.10,.001),(0,0,.060),'paper',.002)
        label('COTTON / 50 g',(0,-.012,.061),.007,'graphite')
    else:
        lathe('Thread spool core',[(.010,0),(.037,0),(.038,.003),(.037,.006),(.014,.007),(.014,.097),(.037,.098),(.038,.102),(.036,.106),(.010,.106),(.010,0)],mat='wood')
        ring('Cotton winding body',.031,.014,.086,(0,0,.052),'thread_teal')
        helix('Fine wound thread',.0312,.0011,77,(0,0,.01),.00055,'thread_teal',samples=28)
        ring('Paper spool end label',.031,.011,.0002,(0,0,.1062),'paper')
        label('COTTON',(0,-.019,.1064),.005,'graphite')
        label('100 m',(0,.015,.1064),.005,'graphite')


def cloth_layer(name,width,depth,z,thick=.006,mat='fabric',offset=(0,0),phase=0):
    n=32; m=24; vs=[]
    for side in (0,1):
        for j in range(m+1):
            for i in range(n+1):
                x=(i/n-.5)*width; y=(j/m-.5)*depth
                wave=.0018*math.sin(i/n*PI*6+phase)*math.sin(j/m*PI)
                wave+=.001*math.sin(j/m*PI*9+phase)*(abs(x)/(width/2))**3
                vs.append((x+offset[0],y+offset[1],z+wave+side*thick))
    k=(n+1)*(m+1); fs=[]
    for side in (0,1):
        for j in range(m):
            for i in range(n):
                a=side*k+j*(n+1)+i
                f=(a,a+1,a+n+2,a+n+1)
                fs.append(f if side else tuple(reversed(f)))
    border=list(range(n+1))+[j*(n+1)+n for j in range(1,m+1)]
    border+=[m*(n+1)+i for i in range(n-1,-1,-1)]+[j*(n+1) for j in range(m-1,0,-1)]
    for i,a in enumerate(border):
        b=border[(i+1)%len(border)]; fs.append((a,b,b+k,a+k))
    ob=mesh(name,vs,fs,mat)
    pts=[vs[a+k] for a in border]
    pipe('Fabric sewn folded edge',pts,.0007,'linen',True,False)
    return ob


def model65(v):
    if v=='roll':
        radius=.071
        ring('Fabric roll cardboard core',.025,.021,.39,(0,0,radius),'kraft',axis=(1,0,0))
        ring('Continuous rolled fabric',radius,.025,.39,(0,0,radius),'fabric',axis=(1,0,0),n=80)
        for x in (-.1952,.1952):
            pts=[]
            for i in range(600):
                a=i/599*2*PI*14; r=.026+(.044*i/599)
                pts.append((x,r*math.cos(a),radius+r*math.sin(a)))
            pipe('Visible fabric roll spiral',pts,.00065,'linen',smooth=False)
        cloth_layer('Unrolled fabric leading edge',.39,.14,.001,.004,'fabric',(0,-.10),1)
    else:
        for j in range(7):
            cloth_layer('Folded textile layer',.395-(j%2)*.009,.290-j*.001,.002+j*.010,.008,'fabric',((j%3-1)*.002,0),j*.7)
        # Turned fold at the rear joins pairs of fabric layers.
        for j in range(3):
            pipe('Rounded continuous fabric fold',[(-.195,.145,.009+j*.020),(0,.147,.009+j*.020),(.193,.145,.009+j*.020)],.006,'fabric')
        box('Woven selvage label',(.028,.016,.0004),(.154,-.106,.071),'paper',.0006)
        label('LINEN',(.154,-.108,.0714),.004,'graphite')


def model66(v):
    # Flat artist's brush, resting on its broad ferrule face.
    lathe('Turned lacquered brush handle',[(0,0),(.002,0),(.004,.02),(.0053,.08),(.005,.143),(.0042,.155),(0,.157)],(0,.106,.006),'wood',48,axis=(0,-1,0))
    box('Flattened nickel ferrule',(.016,.033,.009),(0,-.062,.006),'aluminium',.002)
    for y in (-.050,-.074): box('Crimped ferrule bead',(.0165,.0014,.0095),(0,y,.006),'steel',.0005)
    # Bristle tips vary individually, with a curved filbert silhouette.
    rng=random.Random(66)
    for j in range(55):
        x=(j%11-5)*.00125; zz=.003+(j//11)*.0014
        length=.027+.010*math.sqrt(max(0,1-(x/.008)**2))+rng.random()*.002
        pipe('Natural brush bristle',[(x,-.077,zz),(x*1.05,-.094,zz+.0004),(x*.9,-.077-length,zz+.0001)],.00055,'kraft')
    label('FILBERT  12',(0,.001,.0112),.0037,'graphite',rot=PI/2)


def model67(v):
    # Soft aluminium artist paint tube with sealed crimp and screwed cap.
    ob=loft('Squeezable paint tube',[(0,0,0,.014,.006),(0,0,.010,.021,.009),(0,0,.073,.020,.009),(0,0,.091,.013,.008),(0,0,.097,.005,.005)],'paper',n=48)
    ob.rotation_euler=(PI/2,0,0); ob.location=(0,.052,.010)
    box('Folded aluminium tail seal',(.040,.006,.004),(0,.053,.010),'steel',.0007)
    for j in range(3): box('Tail seal embossed ridge',(.038,.0007,.0043),(0,.050+j*.0013,.010),'aluminium',.0002)
    cyl('Paint tube neck',.006,.008,(0,-.049,.010),'aluminium',.0004,axis=(0,1,0))
    cyl('Ribbed screw cap',.009,.016,(0,-.061,.010),'graphite',.001,axis=(0,1,0))
    for j in range(24):
        a=j*2*PI/24
        cyl('Cap fluting',.00055,.014,(.009*math.cos(a),-.061,.010+.009*math.sin(a)),'graphite',.0001,axis=(0,1,0),n=8)
    def tube_surface(x,y):
        z=.052-y
        if z<.010:
            t=max(0,z/.010); rx=.014+.007*t; ry=.006+.003*t
        elif z<.073:
            t=(z-.010)/.063; rx=.021-.001*t; ry=.009
        else:
            t=min(1,(z-.073)/.018); rx=.020-.007*t; ry=.009-.001*t
        return .010+ry*math.sqrt(max(0,1-(x/rx)**2))
    printed_patch('Printed pigment colour swatch',(0,-.021),.027,.022,tube_surface,'blue')
    for text,p,size,mat in [('STUDIO',(0,.026,.0194),.006,'graphite'),('ARTIST COLOUR',(0,.016,.0195),.0037,'graphite'),('ULTRAMARINE',(0,-.003,.0196),.0033,'graphite'),('40 ml',(0,-.020,.0198),.004,'paper')]:
        conform_print(label(text,p,size,mat),tube_surface,offset=.00028)


def model68(v):
    spool(.06,.09,'copper',.016)
    pipe('Loose tinned wire end',[(.050,-.008,.085),(.074,-.006,.032),(.080,-.041,.003),(.038,-.075,.003)],.0013,'copper')
    cyl('Stripped solder end',.0013,.012,(.032,-.077,.003),'steel',.0001,axis=(1,.3,0),n=16)
    box('Wire spool label',(.032,.018,.0002),(0,.035,.0902),'paper',.001)
    label('Cu / 0.8 mm',(0,.033,.0905),.004,'graphite')


def model69(v):
    # True wall thickness keeps the open variant usable from every angle.
    w=.4; d=.3; h=.3; t=.004
    box('Carton bottom',(w,d,t),(0,0,t/2),'kraft',.001)
    for s in (-1,1):
        box('Carton side wall',(t,d,h-t),(s*(w-t)/2,0,(h+t)/2),'kraft',.0008)
        box('Carton end wall',(w-t*2,t,h-t),(0,s*(d-t)/2,(h+t)/2),'kraft',.0008)
        # Corrugated ply edge is visible around the upper cut.
        for j in range(40):
            box('Corrugated board ply',(.002,t*.55,.001),( -.19+j*.0096,s*.148,.3005),'wood',.0002)
    if v=='open':
        for s in (-1,1):
            box('Open long carton flap',(.197,d,.003),(s*.237,0,.360),'kraft',.0008,rot=(0,-s*.77,0))
            box('Open short carton flap',(.39,.142,.003),(0,s*.193,.326),'kraft',.0008,rot=(s*.44,0,0))
        box('Interior kraft fold seam',(.391,.002,.001),(0,0,.0044),'wood',.0002)
    else:
        for s in (-1,1): box('Closed top flap',(.197,.297,.003),(s*.100,0,.3015),'kraft',.0005)
        box('Packing tape across top',(.052,.301,.00035),(0,0,.3033),'wood',.0001)
        for s in (-1,1): box('Packing tape end',(.052,.00035,.08),(0,s*.1503,.263),'wood',.0001)
    box('Shipping label',(.137,.0003,.081),(.071,-.1504,.187),'paper',.0006)
    label('NEOSPACE',(.071,-.1507,.205),.012,'graphite',True)
    label('STUDIO MATERIALS',(.071,-.1507,.190),.006,'graphite',True)
    barcode((.071,-.1508,.171),.104,.017,True)
    label('HANDLE WITH CARE',(-.090,-.1506,.092),.008,'graphite',True)
    for x in (-.135,-.103):
        pipe('This way up arrow',[(x,-.1505,.135),(x,-.1505,.163)],.001,'graphite',smooth=False)
        mesh('Printed this way up arrowhead',[(x-.005,-.1506,.157),(x+.005,-.1506,.157),(x,-.1506,.165)],[(0,1,2)],'graphite',smooth=False)
    # Side-side box corner stitches read through warm fibre texture.
    for j in range(8): box('Side carton joint staple',(.005,.001,.001),(.197,-.080+j*.02,.22),'steel',.0002)


def model70(v):
    # A stand-up pouch has a gusset, pinched top seal and intentionally soft sides.
    n=56; rows=18; vs=[]
    for j in range(rows+1):
        z=.004+j*.216/rows
        u=j/rows; rx=.073*(.94+.06*math.sin(PI*u)); ry=.019*math.sin(PI*(u*.85+.1))
        if j==rows: ry=.0016
        for i in range(n):
            a=i*2*PI/n
            ripple=.0012*math.sin(7*a+u*12)*math.sin(PI*u)
            vs.append(((rx+ripple)*math.cos(a),(ry+ripple*.45)*math.sin(a),z))
    fs=[tuple(reversed(range(n))),tuple(range(rows*n,(rows+1)*n))]
    for j in range(rows):
        fs += [(j*n+i,j*n+(i+1)%n,(j+1)*n+(i+1)%n,(j+1)*n+i) for i in range(n)]
    mesh('Formed kraft retail pouch',vs,fs,'kraft')
    for s in (-1,1): pipe('Heat sealed pouch side',[(s*.070,-.001,.010),(s*.074,-.001,.092),(s*.071,-.001,.215)],.0017,'wood')
    box('Resealable zip seam',(.137,.004,.005),(0,0,.199),'wood',.001)
    box('Heat seal top band',(.141,.004,.006),(0,0,.217),'kraft',.001)
    def pouch_surface(x,z,side=1):
        u=(z-.004)/.216; rx=.073*(.94+.06*math.sin(PI*u)); ry=.019*math.sin(PI*(u*.85+.1))
        a=side*math.acos(max(-.999,min(.999,x/rx)))
        for k in range(5):
            ripple=.0012*math.sin(7*a+u*12)*math.sin(PI*u)
            a=side*math.acos(max(-.999,min(.999,x/(rx+ripple))))
        return (ry+ripple*.45)*math.sin(a)
    front=lambda x,z:pouch_surface(x,z,-1)
    back=lambda x,z:pouch_surface(x,z,1)
    printed_patch('Printed product label',(0,.120),.089,.089,front,'paper',plane='front',offset=-.00025)
    for text,z,size in [('EVERYDAY',.145,.011),('COFFEE',.128,.016),('WHOLE BEAN / 250 g',.099,.005),('ROASTED WITH CARE',.088,.0043)]:
        conform_print(label(text,(0,-.0194,z),size,'graphite',True),front,plane='front',offset=-.0005)
    printed_patch('Product label accent',(0,.116),.071,.004,front,'teal',plane='front',offset=-.0005)
    printed_patch('Back ingredient panel',(0,.111),.07,.052,back,'paper',plane='back',offset=.00025)
    for j in range(6): printed_patch('Ingredient print line',(0,.130-j*.004),.046-(j%3)*.008,.0007,back,'graphite',plane='back',offset=.0005)


def model71(v):
    # Scanner handle, back heel and swept optical head, with no unwanted stand.
    box('Scanner handle resting heel',(.048,.067,.015),(0,.020,.009),'rubber',.006)
    loft('Ergonomic scanner grip',[(0,.023,.011,.023,.029),(0,.017,.035,.021,.024),(0,-.001,.097,.018,.023),(0,-.009,.129,.024,.026)],'graphite')
    box('Scanner optical head',(.080,.089,.052),(0,-.021,.144),'graphite',.016,rot=(.09,0,0))
    box('Optical rubber bumper',(.076,.006,.041),(0,-.068,.145),'rubber',.008)
    box('Red filtered optical window',(.064,.0015,.026),(0,-.0715,.147),'red',.004)
    box('Scan window glass',(.058,.0004,.018),(0,-.0724,.147),'glass',.003)
    pipe('Optical accent seam',[(-.031,-.064,.164),(-.035,-.006,.169),(.035,-.006,.169),(.031,-.064,.164)],.0014,'teal')
    box('Scan trigger',(.028,.006,.024),(0,-.031,.104),'orange',.004,rot=(.3,0,0))
    for j in range(4): pipe('Handle grippy rib',[(-.016,-.005,.042+j*.012),(0,-.010,.041+j*.012),(.016,-.005,.042+j*.012)],.001,'rubber')
    box('Scanner status light',(.014,.004,.0015),(0,-.026,.171),'teal',.001)
    label('SCAN',(0,.003,.171),.009,'white')
    box('USB charging contact',(.012,.007,.001),(0,.033,.001),'steel',.0005)


def model72(v):
    feet(.045,.059,.0025,.006)
    box('Thermal label printer lower case',(.130,.174,.059),(0,0,.035),'graphite',.010)
    box('Clamshell join gasket',(.129,.171,.002),(0,0,.064),'rubber',.0005)
    box('Thermal label printer upper case',(.128,.170,.047),(0,.002,.089),'white',.014)
    box('Label feed slot',(.099,.003,.007),(0,-.087,.049),'graphite',.001)
    cyl('Rubber platen feed roller',.006,.096,(0,-.080,.049),'rubber',.0003,axis=(1,0,0))
    # Thin label exits slot and curls naturally onto the supporting surface.
    vs=[]; fs=[]
    for j in range(21):
        t=j/20; y=-.086-.080*t; z=.046*(1-t)**2+.004
        vs.extend([(-.046,y,z),(.046,y,z)])
    for j in range(20): fs.append((j*2+2,j*2+3,j*2+1,j*2))
    ob=mesh('Fed adhesive shipping label',vs,fs,'paper')
    solid=ob.modifiers.new('Adhesive paper thickness','SOLIDIFY'); solid.thickness=.00015
    barcode((0,-.151,.0072),.063,.014)
    label('DISPATCH',(0,-.160,.006),.005,'graphite')
    box('Clear label-roll inspection window',(.047,.083,.0013),(0,.011,.113),'glass',.009)
    cyl('Feed button',.009,.002,(0,-.059,.112),'teal',.001)
    for s in (-1,1): box('Lid release tab',(.004,.029,.017),(s*.064,0,.059),'graphite',.001)
    box('USB port inset',(.011,.004,.006),(.025,.087,.026),'steel',.0004)
    cyl('Power jack',.005,.003,(-.025,.088,.026),'rubber',.0005,axis=(0,1,0))
    label('THERMAL / 4"',(0,-.018,.114),.005,'graphite')


def model73(v):
    box('Terminal lower rubber case',(.090,.170,.033),(0,0,.018),'graphite',.011)
    box('Terminal upper body',(.087,.165,.018),(0,0,.042),'white',.009)
    box('Screen black surround',(.072,.061,.002),(0,.040,.052),'graphite',.004)
    box('Payment screen',(.064,.049,.0005),(0,.040,.0533),'screen',.002)
    label('READY',(0,.048,.0537),.009,'white')
    label('Tap, insert or swipe',(0,.030,.0537),.004,'white')
    for row in range(4):
        for col in range(3):
            x=-.022+col*.022; y=-.009-row*.019
            c='graphite' if row<3 else ['red','orange','green'][col]
            box('Tactile payment key',(.017,.013,.003),(x,y,.052),c,.002)
            text=str(row*3+col+1) if row<3 else ['×','0','OK'][col]
            label(text,(x,y-.003,.0538),.006,'white')
    box('Chip card slot',(.058,.002,.004),(0,-.0855,.021),'graphite',.001)
    box('Magnetic stripe reader channel',(.003,.095,.004),(.043,.014,.049),'graphite',.001)
    for r in (.003,.006,.009):
        pts=[(.020+r*math.cos(.3+j*PI/16),.067+r*math.sin(.3+j*PI/16),.0535) for j in range(15)]
        pipe('Contactless symbol',pts,.0005,'white',smooth=False)
    feet(.029,.057,.002,.005)


def model74(v):
    # Hand-held packing tape gun rests on its flattened handle heel and roll.
    loft('Tape gun ergonomic handle',[(0,.026,.006,.023,.031),(0,.026,.018,.025,.031),(0,.033,.066,.018,.024),(0,.017,.108,.025,.029)],'teal')
    box('Pressed steel dispenser chassis',(.057,.119,.007),(0,-.021,.109),'steel',.002,rot=(.09,0,0))
    for s in (-1,1): box('Roll axle support cheek',(.006,.055,.048),(s*.029,.047,.117),'teal',.004)
    ring('Packing tape wound roll',.052,.038,.048,(0,.055,.124),'kraft',axis=(1,0,0),n=80)
    ring('Cardboard tape core',.038,.034,.049,(0,.055,.124),'paper',axis=(1,0,0))
    cyl('Tape roll spindle',.012,.068,(0,.055,.124),'graphite',.001,axis=(1,0,0))
    cyl('Black pressure roller',.013,.054,(0,-.062,.116),'rubber',.0006,axis=(1,0,0))
    tape_path=[(.055,.177),(.029,.169),(.003,.158),(-.023,.147),(-.049,.136),(-.070,.128),(-.085,.143)]
    tape_verts=[(x,y,z) for y,z in tape_path for x in (-.024,.024)]
    tape_faces=[(j*2+2,j*2+3,j*2+1,j*2) for j in range(len(tape_path)-1)]
    tape=mesh('Continuous tape from roll through roller to cutter',tape_verts,tape_faces,'kraft')
    solid=tape.modifiers.new('Adhesive tape thickness','SOLIDIFY'); solid.thickness=.00015
    for x in (-.027,.027):
        pipe('Folded steel cutter support',[(x,-.058,.111),(x,-.079,.126),(x,-.088,.145)],.003,'steel',smooth=False)
    box('Serrated cutter blade',(.060,.008,.0015),(0,-.086,.142),'steel',.0003)
    for j in range(25):
        poly('Cutter triangular tooth',[(-.03+j*.0024,-.090),(-.0288+j*.0024,-.094),(-.0276+j*.0024,-.090)],.141,.0012,'steel',0)
    box('Safety blade guard',(.064,.005,.010),(0,-.090,.151),'teal',.001)
    for j in range(5):
        z=.022+j*.011; t=(z-.018)/.048
        cy=.026+t*.007; rx=.025-t*.007; ry=.031-t*.007
        pts=[]
        for k in range(9):
            x=rx*(-.7+k*.175)
            pts.append((x,cy-ry*math.sqrt(1-(x/rx)**2)-.0003,z))
        pipe('Integrated tape-gun handle traction rib',pts,.00075,'rubber',smooth=False)
    screw((0,.007,.113),.004)


def model75(v):
    ring('Kraft paper roll',.074,.023,.600,(0,0,.075),'kraft',axis=(1,0,0),n=96)
    ring('Cardboard roll core',.023,.018,.601,(0,0,.075),'wood',axis=(1,0,0))
    for x in (-.3004,.3004):
        pts=[]
        for j in range(721):
            t=j/720; a=t*32*PI; r=.024+t*.049
            pts.append((x,r*math.cos(a),.075+r*math.sin(a)))
        pipe('Paper rolled edge courses',pts,.0004,'wood',smooth=False)
    vs=[]; fs=[]
    for j in range(25):
        t=j/24; y=-.045-t*.120; z=.017*(1-t)**2+.0015
        for i in range(9): vs.append((-.298+i*.0745,y,z+.0007*math.sin(i*.9+t*5)))
    for j in range(24):
        for i in range(8):
            k=j*9+i; fs.append((k+9,k+10,k+1,k))
    ob=mesh('Loose kraft paper leading sheet',vs,fs,'kraft')
    solid=ob.modifiers.new('Kraft paper thickness','SOLIDIFY'); solid.thickness=.00025


def model76(v):
    feet(.087,.107,.004,.010)
    box('Weighing instrument case',(.245,.297,.044),(0,0,.029),'white',.012)
    box('Platform support shadow line',(.229,.223,.008),(0,.029,.055),'graphite',.004)
    box('Stainless weighing platform',(.230,.225,.014),(0,.029,.066),'steel',.006)
    box('Control display recess',(.186,.045,.001),(0,-.114,.052),'graphite',.005)
    box('Backlit scale display',(.096,.030,.001),(-.024,-.114,.053),'screen',.002)
    label('0.000 kg',(-.025,-.120,.0538),.011,'white')
    for x,word,col in [(.049,'UNIT','teal'),(.077,'TARE','graphite')]:
        cyl('Sealed scale key',.011,.002,(x,-.114,.054),col,.001)
        label(word,(x,-.116,.0553),.0037,'white')
    label('MAX 5 kg / d 1 g',(-.057,-.091,.0525),.004,'graphite')


def model77(v):
    for s in (-1,1):
        cx=s*.052
        ball('Supple coated glove palm',(.042,.055,.012),(cx,-.010,.014),'fabric')
        ball('Continuous nitrile grip palm',(.040,.052,.008),(cx,-.012,.006),'rubber')
        # Four individually shaped finger sleeves with tapered rounded tips.
        lengths=[.057,.080,.087,.074]
        for j in range(4):
            xx=cx-.029+j*.019
            length=lengths[j]
            pipe('Glove finger sleeve',[(xx,.020,.014),(xx+(j-1.5)*.001,.045,.014),(xx+(j-1.5)*.002,.035+length,.012)],.010,'fabric')
            pipe('Finger nitrile gripping surface',[(xx,.023,.006),(xx,.049,.006),(xx+(j-1.5)*.002,.034+length,.006)],.008,'rubber')
            for k in range(2):
                pipe('Finger articulation seam',[(xx-.007,.049+k*.019,.022),(xx,.050+k*.019,.024),(xx+.007,.049+k*.019,.022)],.0005,'linen')
        pipe('Glove curved thumb',[(cx+s*.029,-.029,.014),(cx+s*.054,-.008,.014),(cx+s*.056,.030,.012)],.013,'fabric')
        pipe('Thumb protective coating',[(cx+s*.034,-.025,.007),(cx+s*.050,-.009,.007),(cx+s*.055,.030,.006)],.010,'rubber')
        box('Elastic knitted cuff',(.069,.045,.017),(cx,-.075,.013),'fabric',.008)
        for k in range(17):
            box('Cuff knitted rib',(.0012,.036,.001),(cx-.030+k*.0037,-.075,.022),'linen',.0004)
        label('GRIP / M',(cx,-.028,.026),.006,'graphite')


def model78(v):
    # Two curved polycarbonate lenses, ventilated wraparound frame and arms.
    for s in (-1,1):
        pts=[]; vs=[]; n=64; nr=8
        cx=s*.038
        for j in range(nr+1):
            f=j/nr
            for i in range(n):
                a=i*2*PI/n
                x=cx+.037*f*math.cos(a); z=.034+.026*f*math.sin(a)
                y=-.035+.011*f*f+.04*(x*x)
                vs.append((x,y,z))
        fs=[]
        for j in range(nr):
            for i in range(n):
                fs.append(((j+1)*n+i,(j+1)*n+(i+1)%n,j*n+(i+1)%n,j*n+i))
        ob=mesh('Curved clear polycarbonate safety lens',vs,fs,'glass')
        solid=ob.modifiers.new('Polycarbonate lens thickness','SOLIDIFY'); solid.thickness=.0012
        pipe('Goggle soft sealing rim',[vs[nr*n+i] for i in range(n)],.0035,'graphite',True,False)
        pipe('Safety glasses side arm',[(s*.074,-.021,.044),(s*.084,.006,.045),(s*.079,.055,.036),(s*.068,.071,.017)],.0038,'graphite')
        box('Arm hinge',(.008,.010,.013),(s*.075,-.011,.043),'steel',.001)
        for j in range(4):
            box('Vent frame slot',(.001,.004,.002),(s*.079,.002+j*.007,.036),'rubber',.0004)
    pipe('Goggle nose bridge',[(-.011,-.025,.038),(0,-.027,.044),(.011,-.025,.038)],.0035,'graphite')
    for s in (-1,1): ball('Soft nose pad',(.005,.006,.009),(s*.008,-.020,.022),'rubber',n=20,rings=12)


def model79(v):
    # Hollow injection-moulded shell. Its rim/inside remain visible when moved.
    n=80; rows=24; vs=[]
    for inner in (False,True):
        for j in range(rows+1):
            a=(j/rows)*(PI/2-.015)
            for i in range(n):
                t=i*2*PI/n
                rx=.111-(.003 if inner else 0); ry=.130-(.003 if inner else 0)
                z=.020+(.140-(.003 if inner else 0))*math.sin(a)
                vs.append((rx*math.cos(a)*math.cos(t),ry*math.cos(a)*math.sin(t),z))
    stride=(rows+1)*n; fs=[]
    for side in range(2):
        for j in range(rows):
            for i in range(n):
                k=side*stride+j*n+i; q=side*stride+j*n+(i+1)%n
                f=(k,q,q+n,k+n); fs.append(tuple(reversed(f)) if side else f)
    for i in range(n): fs.append((i,(i+1)%n,stride+(i+1)%n,stride+i))
    mesh('Protective hard-hat shell',vs,fs,'orange')
    # Elliptical brim flares out further over the eyes.
    vs=[]
    for row in (0,1):
        for i in range(n):
            a=i*2*PI/n; front=max(0,-math.sin(a))
            rx=.109+row*.008; ry=.129+row*(.007+.028*front**4)
            vs.append((rx*math.cos(a),ry*math.sin(a),.020-row*.005))
    fs=[(i+n,(i+1)%n+n,(i+1)%n,i) for i in range(n)]
    ob=mesh('Swept sun visor and brim',vs,fs,'orange')
    solid=ob.modifiers.new('Rolled brim wall thickness','SOLIDIFY'); solid.thickness=.0018
    pipe('Rolled safety helmet brim edge',vs[n:],.0018,'orange',True,False)
    for x in (-.025,0,.025):
        pts=[]
        for j in range(21):
            y=-.094+j*.188/20
            z=.020+.141*math.sqrt(max(0,1-(x/.112)**2-(y/.131)**2))
            pts.append((x,y,z+.002))
        pipe('Moulded crown reinforcement ridge',pts,.0032 if x==0 else .002,'orange')
    ellipse('Adjustable internal head band',.094,.109,(0,0,.021),.006,'rubber')
    for s in (-1,1): pipe('Textile suspension strap',[(s*.089,0,.025),(s*.047,0,.092),(0,0,.11),(-s*.047,0,.092),(-s*.089,0,.025)],.006,'graphite')
    box('Ratchet adjustment housing',(.041,.016,.026),(0,.112,.029),'graphite',.005)
    cyl('Ratchet wheel',.013,.008,(0,.124,.028),'graphite',.001,axis=(0,1,0))


def model80(v):
    box('Sample tray base',(.300,.200,.005),(0,0,.003),'aluminium',.004)
    for s in (-1,1):
        box('Sample tray end lip',(.298,.004,.028),(0,s*.098,.018),'aluminium',.002)
        box('Sample tray side lip',(.004,.193,.028),(s*.148,0,.018),'aluminium',.002)
    # Removable foam insert holds a curated selection of actual test coupons.
    box('Protective tray liner',(.283,.183,.003),(0,0,.007),'rubber',.005)
    for j,mat in enumerate(['wood','steel','ceramic','teal']):
        box('Material test coupon',(.048,.060,.008),(-.105+j*.070,.030,.013),mat,.0015)
        label(['OAK','304','CERAMIC','POLYMER'][j],(-.105+j*.070,-.015,.009),.005,'paper')
    for j in range(5):
        cyl('Inspection sample pellet',.011,.008,(-.089+j*.044,-.057,.013),'aluminium' if j%2 else 'brass',.0008)
    box('Tray identifier plate',(.054,.0005,.013),(0,-.1005,.018),'paper',.0007)
    label('SAMPLES / A-04',(0,-.101,.015),.004,'graphite',True)


def model81(v):
    scale=1 if v=='500ml' else .8
    # Slight conical walls, real inside floor, rounded lip, and pouring beak.
    profile=[(0,0),(.039,0),(.044,.004),(.045,.116),(.045,.120),(.043,.121),(.042,.117),(.041,.008),(.037,.004),(0,.004)]
    profile=[(r*scale,z*scale) for r,z in profile]
    lathe('Borosilicate beaker thick glass wall',profile,mat='glass',n=96)
    # A shallow raised pouring lip is part of the rim silhouette.
    pipe('Pouring lip',[(-.014*scale,-.042*scale,.119*scale),(0,-.051*scale,.121*scale),(.014*scale,-.042*scale,.119*scale)],.0015*scale,'glass')
    for j in range(1,6):
        z=(.016+j*.016)*scale
        box('Beaker fired graduation',(.015*scale,.00015,.0008*scale),(-.011*scale,-.0445*scale,z),'white',0)
        label(str(j*(100 if v=='500ml' else 50)),(.011*scale,-.0448*scale,z-.002*scale),.0045*scale,'white',True)
    label('500 mL' if v=='500ml' else '250 mL',(0,-.045*scale,.106*scale),.006*scale,'white',True)
    label('BORO 3.3',(0,-.045*scale,.014*scale),.004*scale,'white',True)


def model82(v):
    # Three loose test tubes. No supporting rack or unrelated furniture.
    for j in range(3):
        x=(j-1)*.027; y=(j%2)*.012-.075
        profile=[(0,0),(.003,.0005),(.006,.0023),(.008,.005),(.009,.009),(.009,.145),(.0095,.148),(.0088,.150),(.0074,.150),(.0072,.147),(.0072,.011),(.006,.007),(.003,.005),(0,.004)]
        lathe('Closed rounded test tube with open mouth',profile,(x,y,.0095),'glass',64,axis=(0,1,0))
        ring('Adhesive specimen label',.00935,.0091,.036,(x,y+.09,.0095),'paper',axis=(0,1,0))
        label('S-'+str(101+j),(x,y+.086,.0191),.0035,'graphite',rot=PI/2)
        # Fine glass rolled mouth edge, visible from the end.
        ring('Fire polished tube rim',.0096,.0073,.0018,(x,y+.149,.0095),'glass',axis=(0,1,0))


def model83(v):
    lathe('Double wall stainless pet bowl',[(.055,.004),(.076,.004),(.087,.008),(.090,.015),(.089,.020),(.076,.061),(.073,.065),(.069,.065),(.066,.060),(.059,.018),(.052,.012),(0,.012),(0,.006),(.055,.004)],mat='steel',n=96)
    ring('Non-slip bonded bowl ring',.090,.077,.008,(0,0,.006),'rubber')
    # Shallow embossed paw-print on front, integrated into the body surface.
    ball('Paw print central stamp',(.008,.0003,.007),(0,-.081,.035),'graphite',24,12)
    for x,z in [(-.010,.045),(0,.049),(.010,.045)]: ball('Paw print toe stamp',(.0033,.0003,.004),(x,-.079,z),'graphite',20,12)


def leaf(name,start,end,width,mat='leaf',bend=.003):
    a=Vector(start); b=Vector(end); d=b-a
    cross=d.cross(Vector((0,0,1)))
    if cross.length<.001: cross=Vector((1,0,0))
    cross.normalize(); vs=[]; fs=[]
    for j in range(13):
        t=j/12; center=a+d*t+Vector((0,0,bend*math.sin(PI*t)))
        w=width*math.sin(PI*t)**.8
        vs.extend([tuple(center-cross*w),tuple(center+Vector((0,0,.0014*math.sin(PI*t)))),tuple(center+cross*w)])
    for j in range(12):
        k=j*3; fs.extend([(k,k+3,k+4,k+1),(k+1,k+4,k+5,k+2)])
    ob=mesh(name,vs,fs,mat)
    sol=ob.modifiers.new('Leaf thickness','SOLIDIFY'); sol.thickness=.00025
    pipe('Leaf central vein',[start,tuple((a+b)*.5+Vector((0,0,bend))),end],.00035,'green')


def model84(v):
    lathe('Reusable tapered nursery pot',[(.025,0),(.028,0),(.042,.057),(.043,.061),(.042,.064),(.039,.064),(.038,.058),(.026,.005),(.024,.004),(.025,0)],mat='terracotta',n=72)
    ring('Nursery pot floor with central drainage aperture',.025,.003,.003,(0,0,.0035),'terracotta',n=72)
    cyl('Dark moist potting compost',.037,.004,(0,0,.055),'soil',.001,n=64)
    for i in range(12):
        a=i*2*PI/12
        pipe('Fine moulded nursery-pot flute',[(.028*math.cos(a),.028*math.sin(a),.005),(.038*math.cos(a),.038*math.sin(a),.048)],.0006,'terracotta')
    for j in range(3):
        angle=j*2*PI/3; x=.01*math.cos(angle); y=.01*math.sin(angle)
        top=(x*1.4,y*1.4,.123-j*.012)
        pipe('Young seedling stem',[(x,y,.056),(x*.8,y*.8,.086),top],.0012,'green')
        for k in range(3):
            z=.077+k*.017-j*.003
            a=angle+k*2.1
            start=(x,y,z); end=(x+.031*math.cos(a),y+.031*math.sin(a),z+.006)
            leaf('Tender seedling leaf',start,end,.009,bend=.005)
    # Soil is not a flat featureless disk: varied aggregates remain restrained.
    rng=random.Random(84)
    for j in range(20):
        a=rng.random()*PI*2;r=.034*math.sqrt(rng.random())
        ball('Compost aggregate',(.0018,.0013,.0008),(r*math.cos(a),r*math.sin(a),.057),'soil',12,8)


def model85(v):
    # Small powder-coated steel watering can, hollow with a proper filling port.
    lathe('Seamed metal watering can body',[(0,0),(.060,0),(.065,.004),(.068,.025),(.069,.132),(.060,.156),(.030,.165),(.029,.164),(.058,.153),(.066,.131),(.065,.008),(0,.004)],mat='teal',n=96)
    ring('Rolled bottom standing seam',.065,.062,.004,(0,0,.004),'steel')
    ring('Open filling port rolled rim',.031,.028,.003,(0,0,.165),'teal')
    # Curved side handle leaves ample clearance for a real hand.
    pipe('Welded can handle',[(.039,.025,.149),(.065,.068,.193),(.050,.107,.223),(-.011,.106,.223),(-.038,.069,.188),(-.041,.043,.144)],.007,'teal')
    for x in (-.039,.039):
        box('Handle riveted bracket',(.014,.020,.008),(x,.039,.148),'steel',.001)
        screw((x,.039,.153),.002)
    # A tapered swept spout made as a watertight hollow mesh.
    start=Vector((-.051,-.028,.042)); end=Vector((-.193,-.038,.143)); axis=(end-start).normalized()
    cyl('Tapered watering spout',.013,(end-start).length,tuple((start+end)/2),'teal',.0007,axis=axis,top=.006)
    ring('Rose connector collar',.010,.006,.014,tuple(end),'steel',axis=axis)
    center=end+axis*.013
    cyl('Sprinkler rose',.026,.014,tuple(center),'steel',.0008,axis=axis,top=.024,n=72)
    b1=axis.cross(Vector((0,1,0))).normalized();b2=axis.cross(b1)
    for j in range(37):
        a=j*2.39996;r=.021*math.sqrt(j/37)
        p=center+axis*.0075+b1*r*math.cos(a)+b2*r*math.sin(a)
        cyl('Rose water aperture',.00065,.0005,tuple(p),'graphite',0,axis=axis,n=8)
    label('1.5 L',(0,-.0685,.086),.013,'white',True)


def model86(v):
    # One well resolved 220 mm youth basketball, appropriate for sports storage.
    ball('Pebbled composite basketball',(.11,.11,.11),(0,0,.11),'basketball',64,40)
    for a in (0,PI/2):
        pts=[]
        for j in range(97):
            t=j*PI*2/96
            pts.append((.1102*math.cos(t)*math.cos(a),.1102*math.cos(t)*math.sin(a),.11+.1102*math.sin(t)))
        pipe('Recessed rubber great-circle channel',pts,.0015,'rubber',True,False)
    for s in (-1,1):
        pts=[]
        for j in range(97):
            a=j*PI*2/96
            x=s*.059*math.sin(a)**2
            rr=math.sqrt(.1102**2-x*x)
            pts.append((x,rr*math.cos(a),.11+rr*math.sin(a)))
        pipe('Curved basketball panel channel',pts,.0015,'rubber',True,False)
    # Embossed pebbling is provided by the shared elastomer material map.
    label('NEOSPACE',(0,-.1103,.107),.017,'graphite',True)
    label('INDOOR / SIZE 5',(0,-.1095,.091),.005,'graphite',True)
    cyl('Recessed inflation valve',.0025,.0003,(.060,-.083,.071),'graphite',0,axis=(.060,-.083,-.039),n=24)


def build(number, variant='default'):
    """Build an inventory item into the active Blender collection."""
    fn=globals().get('model'+str(number))
    if not fn:
        raise ValueError('Workshop inventory number outside 51–86: '+str(number))
    fn(variant)
