"""Original NEOSPACE electronics / equipment construction recipes.

All dimensions are metres. Blender Z is up, the user-facing side is -Y.
The recipes retain construction components in editable Blender source; the
collection exporter merges compatible materials and generates runtime LODs.
No downloaded mesh, manufacturer mark or brand-specific form is used.
"""
import math
import bpy
from mathutils import Vector

PI = math.pi
VARIANTS = {33: ["closed"]}


def material(name):
    # Names agree with the shared PBR palette; this fallback also permits
    # opening/editing one recipe directly in a clean Blender installation.
    existing = bpy.data.materials.get(name)
    if existing:
        return existing
    import decor_geometry as shared
    return shared.material(name)


def finish(obj, name, mat="Graphite", smooth=True):
    obj.name = name
    if mat:
        obj.data.materials.append(material(mat))
    if obj.type == 'MESH' and smooth:
        for p in obj.data.polygons:
            p.use_smooth = True
    return obj


def bevel(obj, width, segments=3):
    if width > 0:
        mod = obj.modifiers.new("Manufactured edge radii", 'BEVEL')
        mod.width = width
        mod.segments = segments
    if obj.type == 'MESH':
        mod = obj.modifiers.new("Face weighted normals", 'WEIGHTED_NORMAL')
        mod.keep_sharp = True
    return obj


def box(name, pos, size, mat="Graphite", radius=.002, rot=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=pos)
    obj = bpy.context.object
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if rot:
        obj.rotation_euler = rot
    finish(obj, name, mat)
    return bevel(obj, min(radius, min(size)*.45), 4)


def cylinder(name, pos, radius, depth, mat="Steel", axis=(0,0,1), vertices=48, edge=.0007):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=pos)
    obj = bpy.context.object
    obj.rotation_euler = Vector(axis).to_track_quat('Z', 'Y').to_euler()
    finish(obj, name, mat)
    return bevel(obj, min(edge, depth*.2, radius*.2), 3)


def ellipsoid(name, pos, scale, mat="Graphite", segments=40, rings=20):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, radius=1, location=pos)
    obj = bpy.context.object
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(obj, name, mat)


def tube(name, points, radius=.002, mat="Rubber", cyclic=False, resolution=3):
    curve = bpy.data.curves.new(name, 'CURVE')
    curve.dimensions = '3D'
    curve.resolution_u = 16
    curve.bevel_depth = radius
    curve.bevel_resolution = resolution
    spl = curve.splines.new('BEZIER')
    spl.bezier_points.add(len(points)-1)
    for p, co in zip(spl.bezier_points, points):
        p.co = co
        p.handle_left_type = 'AUTO'
        p.handle_right_type = 'AUTO'
    spl.use_cyclic_u = cyclic
    obj = bpy.data.objects.new(name, curve)
    bpy.context.collection.objects.link(obj)
    return finish(obj, name, mat)


def ring(name, pos, major, minor, mat="Steel", axis=(0,0,1), segments=64):
    bpy.ops.mesh.primitive_torus_add(major_radius=major, minor_radius=minor,
        major_segments=segments, minor_segments=8, location=pos)
    obj = bpy.context.object
    obj.rotation_euler = Vector(axis).to_track_quat('Z','Y').to_euler()
    return finish(obj, name, mat)


def bar(name, a, b, radius, mat="Steel", vertices=24):
    av, bv = Vector(a), Vector(b)
    return cylinder(name, (av+bv)/2, radius, (bv-av).length, mat, bv-av, vertices)


def text(name, value, pos, size, mat="WhitePrint", rot=(0,0,0), align='CENTER'):
    data = bpy.data.curves.new(name, 'FONT')
    data.body = value
    data.align_x = align
    data.size = size
    data.extrude = .000025
    data.resolution_u = 2
    obj = bpy.data.objects.new(name, data)
    obj.location = pos
    obj.rotation_euler = rot
    bpy.context.collection.objects.link(obj)
    return finish(obj, name, mat)


def screw(name, pos, radius=.0014, axis=(0,0,1), mat="Steel"):
    cylinder(name, pos, radius, radius*.32, mat, axis, vertices=16, edge=radius*.12)
    # Recessed screw slot provides a real silhouette/specular detail.
    norm = Vector(axis).normalized()
    point = Vector(pos)+norm*radius*.19
    ob = box(name+" drive slot", point, (radius*1.25,radius*.23,radius*.08), "Graphite", radius*.05)
    ob.rotation_euler = norm.to_track_quat('Z','Y').to_euler()


def feet(width, depth, z=.003, radius=.006):
    for x in (-width/2,width/2):
        for y in (-depth/2,depth/2):
            cylinder("Non-marking underside foot", (x,y,z), radius, z*2, "Rubber", edge=.001)


def vents(name, pos, count, pitch, length, width=.002, axis="front", mat="Rubber"):
    x,y,z=pos
    for i in range(count):
        offset=(i-(count-1)/2)*pitch
        if axis == "front":
            box(name,(x+offset,y,z),(width,.0005,length),mat,width*.4)
        elif axis == "top":
            box(name,(x+offset,y,z),(width,length,.0005),mat,width*.4)
        else:
            box(name,(x,y+offset,z),(.0005,width,length),mat,width*.4)


def port(name, pos, width=.013, height=.0045, axis="front", color="Graphite"):
    x,y,z=pos
    if axis in ("front","back"):
        direction=-1 if axis == "front" else 1
        box(name+" metal socket",(x,y,z),(width,.002,height),"Aluminium",.001)
        box(name+" recess",(x,y+direction*.0011,z),(width-.0012,.001,height-.001),color,.0007)
        box(name+" contact tongue",(x,y+direction*.0017,z),(width*.72,.0005,height*.19),"Rubber",.0001)
    else:
        direction=1 if axis == "right" else -1
        box(name+" metal socket",(x,y,z),(.002,width,height),"Aluminium",.001)
        box(name+" recess",(x+direction*.0011,y,z),(.001,width-.0012,height-.001),color,.0007)


def outline_solid(name, coords, depth, mat, center_y=0, radius=.002):
    """Extrude an X/Z perimeter along Y; curved coordinate sampling stays editable."""
    n=len(coords)
    verts=[(x,center_y-depth/2,z) for x,z in coords]+[(x,center_y+depth/2,z) for x,z in coords]
    faces=[tuple(reversed(range(n))),tuple(range(n,n*2))]
    faces += [(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)]
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata(verts,[],faces)
    mesh.update()
    ob=bpy.data.objects.new(name,mesh)
    bpy.context.collection.objects.link(ob)
    finish(ob,name,mat)
    return bevel(ob,radius,5)


def apply_boolean(obj, cutter):
    bpy.context.view_layer.objects.active=obj
    mod=obj.modifiers.new('Machined aperture','BOOLEAN')
    mod.operation='DIFFERENCE'
    mod.object=cutter
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cutter,do_unlink=True)


def display(name, pos, width, height, plane="front", theme="off"):
    """Powered-off cover glass: a real device surface, without dummy UI art."""
    if plane == "front":
        box(name+" glass",pos,(width,.001,height),"Display",.003)
    else:
        box(name+" glass",pos,(width,height,.0007),"Display",.003)


def keyboard(cx=0,cy=0,z=.020,width=.330,compact=False):
    base_depth=.118
    box("Keyboard lower case",(cx,cy,z-.009),(width,base_depth,.020),"Aluminium",.006)
    box("Keyboard key well",(cx,cy,z+.001),(width-.015,base_depth-.014,.002),"Graphite",.004)
    # Individually radiused keys, row staggering, enlarged modifiers and a
    # separate space bar create convincing geometry at normal close range.
    rows=["1234567890-=","QWERTYUIOP[]","ASDFGHJKL;'","ZXCVBNM,./"]
    pitch=(width-.039)/13.5
    for r,chars in enumerate(rows):
        yy=cy+.036-r*.021
        start=cx-width/2+.025+r*.0028
        for c,label in enumerate(chars):
            xx=start+c*pitch
            box("Keycap "+label,(xx,yy,z+.005),(pitch*.85,.017,.006),"IvoryPlastic",.002)
            text("Key legend "+label,label,(xx,yy-.0037,z+.0081),.0055,"Graphite")
    box("Space bar",(cx-.016,cy-.047,z+.005),(width*.34,.013,.006),"IvoryPlastic",.002)
    for dx in (-.43,-.36,.28,.35,.42):
        box("Modifier key",(cx+width*dx,cy-.047,z+.005),(pitch*.9,.013,.006),"IvoryPlastic",.002)
    for x in (-width*.4,width*.4):
        box("Keyboard underside skid",(cx+x,cy,z-.020),(width*.07,.055,.002),"Rubber",.001)


def laptop(variant="default"):
    feet(.285,.180,z=.0012,radius=.005)
    box("Lower aluminium unibody",(0,0,.009),(.330,.230,.014),"Aluminium",.008)
    box("Anodised lid seam",(0,0,.0164),(.328,.228,.001),"Graphite",.004)
    box("Palm rest top",(0,0,.0176),(.330,.230,.002),"Aluminium",.005)
    for side in (-1,1):
        port("USB-C",(side*.165,-.033,.010),.009,.003,"right" if side>0 else "side")
        port("USB-C",(side*.165,-.053,.010),.009,.003,"right" if side>0 else "side")
    for x in (-.150,.150):
        for j in range(13):
            cylinder("Speaker perforation",(x,.015+j*.003,.0188),.00065,.00015,"Rubber",vertices=8)
    for x in (-.12,.12):
        cylinder("Torque hinge",(x,.105,.023),.006,.050,"Steel",axis=(1,0,0))
    if variant == "closed":
        box("Closed aluminium lid",(0,0,.022),(.330,.230,.0065),"Aluminium",.007)
        box("Inset neutral lid detail",(0,0,.0254),(.026,.017,.00025),"Steel",.006)
        return
    # Key bed integrated into deck rather than a second external keyboard.
    box("Inset keyboard deck",(0,.036,.0188),(.274,.106,.001),"Graphite",.003)
    rows=["1234567890-=","QWERTYUIOP[]","ASDFGHJKL;'","ZXCVBNM,./"]
    for r,chars in enumerate(rows):
        for j,label in enumerate(chars):
            xx=-.117+j*.021+r*.0017
            yy=.074-r*.022
            box("Laptop key "+label,(xx,yy,.0203),(.018,.018,.0025),"Graphite",.0018)
            text("Laser key "+label,label,(xx,yy-.0032,.02165),.005,"WhitePrint")
    box("Laptop space bar",(0,-.014,.0203),(.090,.014,.0025),"Graphite",.002)
    box("Trackpad border",(0,-.065,.01895),(.110,.063,.0006),"Steel",.006)
    box("Glass trackpad",(0,-.065,.01935),(.108,.061,.00035),"Aluminium",.005)
    # The open panel is a shallow leaning rigid assembly, grouped using an
    # empty so the complete screen, bezel and webcam tilt together.
    before=set(bpy.context.scene.objects)
    box("Lid aluminium shell",(0,.108,.126),(.330,.0065,.215),"Aluminium",.006)
    box("Display black bezel",(0,.1043,.127),(.322,.001,.207),"Graphite",.004)
    display("Laptop display",(0,.1034,.129),.308,.188)
    cylinder("Webcam lens",(0,.1026,.227),.0019,.001,"Glass",axis=(0,-1,0),vertices=24)
    for obj in set(bpy.context.scene.objects)-before:
        # Panel tilts back 12 degrees around its bottom hinge axis.
        y=obj.location.y-.108
        zz=obj.location.z-.020
        obj.location.y=.108+y*math.cos(.209)+zz*math.sin(.209)
        obj.location.z=.020-y*math.sin(.209)+zz*math.cos(.209)
        obj.rotation_euler.x-=.209
    vents("Underside heat exhaust",(0,.077,.0019),24,.006,.022,.0012,"top")
    for x in (-.149,.149):
        for y in (-.095,.095):
            screw("Laptop base fastener",(x,y,.002),.0013,axis=(0,0,-1))


def keyboard_mouse():
    keyboard(cx=-.037,cy=.018,z=.021,width=.335)
    body=ellipsoid("Mouse sculpted shell",(.178,-.006,.017),(.032,.053,.019),"IvoryPlastic")
    box("Mouse underside",(.178,-.006,.004),(.055,.087,.006),"Graphite",.011)
    tube("Mouse button split",[(.178,.009,.035),(.178,.025,.034),(.178,.039,.030)],.00055,"Graphite")
    cylinder("Rubber scroll wheel",(.178,.023,.034),.004,.006,"Rubber",axis=(1,0,0),vertices=32)
    for yy in (-.038,.025):
        box("Mouse underside glide",(.178,yy,.0008),(.032,.010,.0015),"Rubber",.003)
    box("Mouse optical sensor",(.178,-.006,.0006),(.007,.010,.001),"Glass",.002)
    box("Receiver bay",(.178,-.022,.001),(.020,.016,.0007),"Graphite",.002)


def headphones():
    # Continuous headband, soft underside, swivel yokes and upholstered pads.
    pts=[(.079*math.cos(t),.011,.105+.095*math.sin(t)) for t in [PI*i/24 for i in range(25)]]
    # Flattened cross-section is a sprung strap, not a round cable.
    def band(name, start, end, outer, inner, width, mat):
        verts=[]
        n=40
        for i in range(n+1):
            a=start+(end-start)*i/n
            for radius,yy in ((outer,-width/2),(outer,width/2),(inner,-width/2),(inner,width/2)):
                verts.append((radius*math.cos(a),.011+yy,.105+radius*math.sin(a)))
        faces=[]
        for i in range(n):
            k=i*4;q=k+4
            faces.extend([(k,q,q+1,k+1),(k+2,k+3,q+3,q+2),
                          (k,k+2,q+2,q),(k+1,q+1,q+3,k+3)])
        faces.extend([(0,1,3,2),(n*4,n*4+2,n*4+3,n*4+1)])
        mesh=bpy.data.meshes.new(name);mesh.from_pydata(verts,[],faces);mesh.update()
        ob=bpy.data.objects.new(name,mesh);bpy.context.collection.objects.link(ob)
        finish(ob,name,mat);bevel(ob,.001,3)
    band("Spring steel headband",0,PI,.084,.081,.028,"Aluminium")
    band("Padded headband crown",.29,PI-.29,.082,.074,.027,"FabricDark")
    for side in (-1,1):
        x=side*.076
        cylinder("Yoke rotation joint",(x,.008,.099),.009,.012,"Steel",axis=(1,0,0))
        tube("Ear cup fork",[(x,.0,.112),(x,-.025,.091),(x,-.028,.053),(x,.0,.031)],.0034,"Aluminium")
        cup=ellipsoid("Ear cup shell",(x,0,.052),(.020,.038,.052),"Graphite")
        pad=ellipsoid("Memory foam cushion",(x-side*.018,-.002,.052),(.010,.033,.045),"FabricDark")
        ellipsoid("Ear pad acoustic opening",(x-side*.026,-.002,.052),(.0007,.022,.032),"Rubber")
        cylinder("Ear cup badge",(x+side*.018,0,.055),.017,.0006,"Steel",axis=(1,0,0))
        cylinder("Acoustic port",(x+side*.019,.0,.020),.002,.001,"Rubber",axis=(1,0,0),vertices=20)
    for zz in (.045,.060):
        box("Headphone tactile control",(.096,-.022,zz),(.003,.006,.010),"Rubber",.0015)
    text("Left channel indicator","L",(-.061,-.033,.080),.007,"WhitePrint",(PI/2,0,0))
    text("Right channel indicator","R",(.061,-.033,.080),.007,"WhitePrint",(PI/2,0,0))


def mobile_device(phone=False):
    w,d,h=(.075,.155,.008) if phone else (.180,.250,.008)
    r=.009 if phone else .011
    box("Precision aluminium enclosure",(0,0,h/2),(w,d,h),"Aluminium",r)
    box("Front glass seal",(0,0,h+.0002),(w-.0015,d-.0015,.0007),"Graphite",r)
    display("Touchscreen",(0,0,h+.0007),w-.009,d-.012,"top")
    box("Front camera capsule",(0,d*.405,h+.0011),(w*.25,.004,.0007),"Graphite",.002)
    cylinder("Front camera optic",(w*.055,d*.405,h+.0017),.0013,.0003,"Glass",vertices=24)
    for y in (.029,.043):
        box("Tactile volume key",(-w/2-.0005,y,h/2),(.0018,.011,.0027),"Steel",.0006)
    box("Sleep key",(w/2+.0004,.022,h/2),(.0014,.017,.0027),"Steel",.0006)
    port("USB-C charging socket",(0,-d/2-.0001,h*.48),.009,.0032)
    for x in (-w*.31,-w*.25,-w*.19,w*.19,w*.25,w*.31):
        cylinder("Bottom speaker grille",(x,-d/2-.0002,h*.48),.0006,.0007,"Rubber",axis=(0,-1,0),vertices=12)
    # The raised rear lens island and underside details are preserved when
    # users rotate the device, not simply omitted below the default view.
    box("Rear camera island",(-w*.29,d*.33,-.0003),(w*.30,d*.17,.0018),"Graphite",.005)
    for y in (d*.29,d*.37):
        cylinder("Rear optic bezel",(-w*.29,y,-.0017),w*.060,.0012,"Steel",axis=(0,0,-1))
        cylinder("Rear optic glass",(-w*.29,y,-.0024),w*.046,.0005,"Glass",axis=(0,0,-1))
    cylinder("Rear camera flash",(-w*.19,d*.31,-.0014),.0019,.0008,"WhitePrint",axis=(0,0,-1))


def speaker():
    feet(.072,.071,z=.0025,radius=.007)
    box("Speaker acoustic enclosure",(0,0,.086),(.100,.100,.162),"Graphite",.012)
    box("Textile speaker grille",(0,-.0504,.087),(.087,.002,.143),"FabricDark",.009)
    ring("Driver surround",(0,-.052,.070),.034,.0022,"Rubber",axis=(0,1,0))
    cylinder("Woofer cone",(0,-.0525,.070),.030,.001,"Graphite",axis=(0,1,0))
    ellipsoid("Driver dust cap",(0,-.054,.070),(.014,.003,.014),"Rubber")
    cylinder("Tweeter mounting",(0,-.052,.133),.012,.0015,"Steel",axis=(0,1,0))
    ellipsoid("Silk dome tweeter",(0,-.054,.133),(.009,.002,.009),"FabricDark")
    cylinder("Volume dial",(.028,-.021,.169),.007,.005,"Aluminium")
    box("Power indicator",(-.026,-.023,.168),(.002,.006,.0004),"Teal",.0006)
    cylinder("Rear bass port",(0,.0507,.061),.013,.0015,"Rubber",axis=(0,1,0))
    port("Speaker rear USB power",(0,.051,.022),.009,.003,"back")
    for x in (-.039,.039):
        for z in (.026,.149): screw("Rear cabinet fixing",(x,.0509,z),.0015,axis=(0,1,0))


def microphone():
    cylinder("Weighted microphone base",(0,0,.009),.061,.018,"Graphite",vertices=64,edge=.004)
    cylinder("Microphone base soft pad",(0,0,.002),.056,.003,"Rubber",vertices=64)
    cylinder("Stand column",(0,.016,.051),.006,.075,"Steel")
    # Yoke mounts the capsule independently of its desk support.
    tube("Microphone U yoke",[(-.039,0,.161),(-.039,0,.083),(0,0,.073),(.039,0,.083),(.039,0,.161)],.004,"Aluminium")
    for x in (-.039,.039):
        cylinder("Capsule tilt screw",(x,0,.153),.009,.010,"Steel",axis=(1,0,0))
    cylinder("Capsule lower barrel",(0,0,.142),.027,.093,"Graphite",vertices=64,edge=.008)
    cylinder("Woven metal grille",(0,0,.211),.027,.063,"Steel",vertices=64,edge=.010)
    ellipsoid("Rounded mesh crown",(0,0,.238),(.026,.026,.014),"Steel")
    for i in range(18):
        zz=.188+i*.0027
        ring("Grille weave circumferential",(0,0,zz),.0273,.0004,"Graphite",segments=48)
    for i in range(24):
        a=i*2*PI/24
        bar("Grille weave longitudinal",(.0274*math.cos(a),.0274*math.sin(a),.188),
            (.0274*math.cos(a),.0274*math.sin(a),.235),.00035,"Graphite",vertices=6)
    cylinder("Microphone gain dial",(0,-.027,.147),.006,.004,"Aluminium",axis=(0,-1,0))
    cylinder("Microphone mute",(0,-.027,.122),.0038,.002,"Rubber",axis=(0,-1,0))
    port("Microphone USB socket",(0,.0275,.106),.009,.003,"back")
    text("Gain dial legend","GAIN",(0,-.029,.160),.0035,"WhitePrint",(PI/2,0,0))


def webcam():
    box("Monitor clip lower jaw",(0,.008,.005),(.055,.046,.010),"Graphite",.004)
    box("Monitor clip rubber liner",(0,-.002,.011),(.045,.031,.003),"Rubber",.002)
    box("Monitor clip hinge arm",(0,.022,.022),(.053,.011,.030),"Graphite",.004,rot=(.3,0,0))
    cylinder("Clip hinge pin",(0,.011,.025),.006,.055,"Steel",axis=(1,0,0))
    box("Webcam moulded body",(0,-.002,.034),(.091,.027,.031),"Graphite",.011)
    box("Webcam face plate",(0,-.016,.034),(.082,.0015,.023),"Aluminium",.006)
    cylinder("Lens focusing bezel",(0,-.019,.034),.010,.005,"Graphite",axis=(0,-1,0))
    cylinder("Lens glass",(0,-.022,.034),.0075,.001,"Glass",axis=(0,-1,0))
    cylinder("Lens aperture",(0,-.0227,.034),.0036,.0005,"Display",axis=(0,-1,0))
    for x in (-.032,.032):
        for zz in (.031,.034,.037):
            cylinder("Microphone perforation",(x,-.017,zz),.00055,.0006,"Rubber",axis=(0,-1,0),vertices=10)
    cylinder("Live indicator",(.019,-.017,.035),.0011,.0005,"Teal",axis=(0,-1,0),vertices=12)


def controller():
    # A single closed ergonomic perimeter is lofted through the full shell:
    # the palm grips are part of the moulding, never separate pill primitives.
    def cubic(a,b,c,d,n=10):
        result=[]
        for i in range(n):
            t=i/n;u=1-t
            result.append((u*u*u*a[0]+3*u*u*t*b[0]+3*u*t*t*c[0]+t*t*t*d[0],
                           u*u*u*a[1]+3*u*u*t*b[1]+3*u*t*t*c[1]+t*t*t*d[1]))
        return result
    half=[]
    for seg in [((0,.052),(.027,.053),(.056,.054),(.068,.040)),
                ((.068,.040),(.080,.023),(.081,-.018),(.077,-.045)),
                ((.077,-.045),(.075,-.069),(.064,-.081),(.052,-.075)),
                ((.052,-.075),(.036,-.066),(.029,-.040),(.022,-.032)),
                ((.022,-.032),(.013,-.027),(.006,-.027),(0,-.028))]:
        half.extend(cubic(*seg))
    half.append((0,-.028))
    perimeter=half+[(-x,y) for x,y in reversed(half[1:-1])]
    def shell(name,layers,mat):
        n=len(perimeter)
        verts=[(x*scale,y*scale,z) for z,scale in layers for x,y in perimeter]
        faces=[tuple(range(n))]
        for layer in range(len(layers)-1):
            a=layer*n;b=(layer+1)*n
            for i in range(n):
                j=(i+1)%n
                faces.append((a+i,b+i,b+j,a+j))
        faces.append(tuple(reversed(range((len(layers)-1)*n,len(layers)*n))))
        mesh=bpy.data.meshes.new(name);mesh.from_pydata(verts,[],faces);mesh.update()
        ob=bpy.data.objects.new(name,mesh);bpy.context.collection.objects.link(ob)
        finish(ob,name,mat)
        # The top is intentionally a flat moulded face for the controls;
        # smoothly changing wall radii form the palm comfort contours.
        mesh.polygons[0].use_smooth=False;mesh.polygons[-1].use_smooth=False
        bevel(ob,.0007,3)
    shell("Controller continuous lower moulding",[(.004,.77),(.007,.86),(.013,.95),(.022,.995),(.028,1)],"Graphite")
    shell("Controller fitted upper moulding",[(.0283,1),(.035,.987),(.043,.955),(.049,.918),(.051,.895)],"IvoryPlastic")
    tube("Controller enclosure join",[(x,y,.0281) for x,y in perimeter],.00032,"Rubber",cyclic=True,resolution=2)
    for side in (-1,1):
        box("Shoulder bumper",(side*.040,.046,.043),(.030,.013,.011),"Graphite",.005)
        box("Analog trigger",(side*.040,.049,.028),(.027,.017,.014),"Graphite",.005)
        cylinder("Analog stick seated socket",(side*.025,-.009,.0518),.012,.0024,"Graphite")
        cylinder("Analog stick shaft",(side*.025,-.009,.057),.004,.010,"Steel")
        cylinder("Analog stick cap",(side*.025,-.009,.063),.009,.004,"Rubber",edge=.0015)
        ring("Thumbstick tactile rim",(side*.025,-.009,.065),.0078,.0007,"Graphite",segments=32)
    # The navigation cross and buttons start at the upper shell's 51 mm face;
    # there is no free gap beneath them or unsupported outer control.
    box("Directional cross horizontal",(-.043,.022,.0524),(.027,.009,.003),"Graphite",.0017)
    box("Directional cross vertical",(-.043,.022,.0523),(.009,.027,.003),"Graphite",.0017)
    for label,dx,dy in (("1",0,.011),("2",.011,0),("3",0,-.011),("4",-.011,0)):
        cylinder("Action button "+label,(.043+dx,.023+dy,.0525),.0045,.003,"Graphite")
        text("Action button legend",label,(.043+dx,.020+dy,.0541),.004,"WhitePrint")
    for x in (-.011,.011): box("Menu button",(x,.030,.0518),(.009,.005,.002),"Graphite",.001)
    cylinder("Home button",(0,.012,.0520),.005,.0024,"Steel")
    port("Controller charge socket",(0,.0518,.033),.009,.0032,"back")
    for x in (-.042,.042): screw("Controller underside screw",(x,-.025,.004),.0014,axis=(0,0,-1))


def console():
    feet(.072,.215,z=.003,radius=.008)
    box("Console internal frame",(0,0,.198),(.087,.243,.384),"Graphite",.014)
    for x in (-.047,.047):
        box("Console powder-coated side shell",(x,0,.198),(.006,.258,.390),"IvoryPlastic",.005)
    box("Front control spine",(0,-.123,.194),(.080,.004,.367),"Graphite",.009)
    box("Optical disc slot",(.018,-.126,.258),(.003,.0006,.112),"Rubber",.001)
    cylinder("Console power key",(-.020,-.126,.342),.005,.001,"Steel",axis=(0,-1,0))
    box("Standby indicator",(-.020,-.127,.331),(.007,.0003,.001),"Teal",.0004)
    port("Console USB socket A",(-.014,-.126,.108),.012,.004)
    port("Console USB socket C",(-.014,-.126,.088),.009,.003)
    vents("Rear exhaust slot",(0,.122,.275),12,.005,.135,.002,"front")
    for z in (.031,.056,.081): port("Rear interface socket",(0,.124,z),.014,.007,"back")
    for x in (-.032,.032):
        for zz in (.027,.375): screw("Rear panel fixing",(x,.123,zz),.0017,axis=(0,1,0))


def camera():
    box("Magnesium camera body",(0,.031,.046),(.132,.055,.080),"Graphite",.009)
    box("Rubberised camera grip",(.046,.018,.046),(.038,.058,.077),"Rubber",.012)
    box("Viewfinder shoulder",(-.016,.030,.089),(.041,.038,.018),"Graphite",.007)
    box("Electronic viewfinder eyecup",(-.016,.061,.085),(.032,.012,.024),"Rubber",.006)
    box("Viewfinder glass",(-.016,.0675,.086),(.021,.001,.013),"Glass",.002)
    # Real lens barrel geometry with telescoping sections, rubber focus rings
    # and a deep optical stack, avoiding a flat painted lens disc.
    cylinder("Lens mount",(-.018,-.004,.048),.034,.007,"Steel",axis=(0,-1,0),vertices=64)
    cylinder("Lens barrel",(-.018,-.047,.048),.031,.080,"Graphite",axis=(0,-1,0),vertices=64,edge=.002)
    for yy in (-.022,-.027,-.032,-.037,-.042,-.047,-.068,-.072,-.076):
        ring("Lens focus rib",(-.018,yy,.048),.0312,.0009,"Rubber",axis=(0,-1,0))
    ring("Lens front bezel",(-.018,-.089,.048),.029,.002,"Steel",axis=(0,-1,0))
    cylinder("Front optical glass",(-.018,-.0895,.048),.0265,.001,"Glass",axis=(0,-1,0),vertices=64)
    cylinder("Optical depth",(-.018,-.0905,.048),.017,.0008,"Display",axis=(0,-1,0),vertices=48)
    cylinder("Iris aperture",(-.018,-.091,.048),.0065,.0006,"Rubber",axis=(0,-1,0),vertices=7)
    box("Camera rear display",(-.024,.060,.040),(.067,.001,.039),"Display",.003)
    box("Camera display live image",(-.024,.0607,.043),(.058,.0002,.026),"Teal",.001)
    text("Camera display exposure","1/125  F4.0",(-.024,.0609,.025),.003,"WhitePrint",(PI/2,0,PI))
    for x in (-.047,.039):
        cylinder("Knurled control dial",(x,.024,.090),.009,.006,"Steel",vertices=40)
        for i in range(20):
            a=2*PI*i/20
            cylinder("Control dial knurl",(x+.009*math.cos(a),.024+.009*math.sin(a),.09),.0006,.005,"Graphite",vertices=6)
    cylinder("Shutter release",(.051,.003,.089),.005,.004,"Aluminium")
    for x in (-.064,.064): ring("Camera strap eye",(x,.034,.078),.003,.001,"Steel",axis=(1,0,0),segments=24)
    cylinder("Tripod threaded boss",(-.009,.026,.005),.004,.001,"Steel",axis=(0,0,-1),vertices=24)
    box("Battery door underside",(.041,.027,.005),(.029,.034,.0007),"Graphite",.003)


def docking_station():
    feet(.110,.043,z=.0015,radius=.004)
    box("Dock aluminium extrusion",(0,0,.014),(.150,.070,.023),"Aluminium",.006)
    for y in (-.035,.035): box("Dock injection moulded end",(0,y,.014),(.143,.002,.018),"Graphite",.004)
    for x in (-.048,-.024,0): port("USB-A data socket",(x,-.0365,.014),.013,.005)
    port("USB-C data socket",(.030,-.0365,.014),.009,.003)
    cylinder("Dock status indicator",(.058,-.037,.014),.001,.0005,"Teal",axis=(0,-1,0),vertices=12)
    for x in (-.052,-.012,.028):
        box("Rear video / network port bezel",(x,.036,.014),(.022,.001,.009),"Steel",.001)
        box("Rear video / network opening",(x,.0366,.014),(.020,.0005,.007),"Rubber",.0008)
    vents("Dock heat slit",(0,.012,.0257),14,.006,.025,.001,"top")
    tube("Dock fitted USB-C cable",[(.064,.035,.014),(.077,.056,.009),(.090,.063,.004),(.118,.044,.004)],.0021,"Rubber")
    box("Dock cable strain relief",(.064,.041,.014),(.010,.015,.008),"Rubber",.003)
    box("Dock USB-C cable moulding",(.122,.043,.004),(.014,.020,.007),"Graphite",.003,rot=(0,0,-.5))
    box("Dock USB-C metal plug",(.129,.030,.004),(.009,.009,.003),"Steel",.001,rot=(0,0,-.5))
    text("Dock USB label","USB",(-.024,-.037,.020),.0035,"WhitePrint",(PI/2,0,0))


def charging_cable():
    # Relaxed, slightly overlapped figure-eight with connectors at both ends.
    points=[(-.079,-.033,.003),(-.055,-.035,.003),(-.027,-.012,.003),(.016,.028,.003),
            (.058,.028,.003),(.072,.006,.003),(.052,-.018,.003),(.007,-.013,.004),
            (-.038,.021,.003),(-.070,.035,.003),(-.084,.014,.003),(-.071,-.008,.003),
            (-.023,-.006,.007),(.026,-.033,.003),(.064,-.037,.003)]
    tube("Woven USB cable",points,.0021,"FabricDark",resolution=4)
    for x,y,angle in ((-.087,-.033,PI/2),(.074,-.037,PI/2)):
        box("Cable connector moulding",(x,y,.004),(.020,.010,.007),"Graphite",.003)
        box("USB-C plug shell",(x+(-.013 if x<0 else .013),y,.004),(.009,.008,.003),"Steel",.0012)
        box("Connector contact opening",(x+(-.0177 if x<0 else .0177),y,.004),(.0005,.0058,.0017),"Rubber",.0005)
        for d in (-.006,-.003,0,.003):
            box("Strain relief rib",(x+d,y,.004),(.001,.0105,.0075),"Rubber",.001)


def power_strip():
    box("Powerboard bottom housing",(0,0,.017),(.300,.061,.030),"Graphite",.009)
    box("Powerboard upper housing",(0,0,.031),(.298,.059,.009),"IvoryPlastic",.007)
    # Angled Australian socket contacts fit the project's Australian context.
    for cx in (-.110,-.049,.012,.073):
        box("Socket raised face",(cx,0,.0363),(.048,.046,.002),"IvoryPlastic",.005)
        for side in (-1,1):
            box("Angled socket contact",(cx+side*.009,.007,.0376),(.0024,.010,.0007),"Rubber",.0004,rot=(0,0,side*.47))
        box("Earth socket contact",(cx,-.009,.0376),(.0024,.010,.0007),"Rubber",.0004)
        text("Outlet rating","10A",(cx,-.020,.0377),.003,"Graphite")
    box("Illuminated rocker surround",(.128,0,.036),(.025,.027,.003),"Graphite",.004)
    box("Power rocker",(.128,0,.038),(.018,.021,.004),"Teal",.003,rot=(.1,0,0))
    text("Power rocker I","I",(.128,.002,.0404),.006,"WhitePrint")
    tube("Powerboard mains lead",[(-.151,.005,.019),(-.176,.006,.010),(-.178,.040,.004),(-.130,.064,.004),(-.081,.065,.004)],.004,"Rubber")
    box("Moulded mains plug",(-.062,.064,.013),(.035,.034,.026),"Graphite",.007)
    for x in (-.070,-.055): box("Mains plug insulated contact",(x,.064,.032),(.004,.009,.013),"Steel",.0006,rot=(0,0,.4 if x<-.06 else -.4))
    box("Mains plug earth contact",(-.062,.054,.032),(.004,.010,.013),"Steel",.0006)
    for x in (-.125,.125):
        box("Underside mounting keyway",(x,0,.0016),(.020,.008,.001),"Rubber",.003)
        screw("Housing safety screw",(x,-.019,.0016),.0018,axis=(0,0,-1))


def remote_control():
    box("Remote lower enclosure",(0,0,.008),(.050,.180,.016),"Graphite",.011)
    box("Remote split line",(0,0,.015),(.049,.177,.001),"Steel",.007)
    box("Remote upper shell",(0,0,.017),(.049,.177,.006),"Graphite",.007)
    cylinder("Power button",(-.012,.070,.021),.0048,.002,"Teal",edge=.0009)
    text("Power glyph","I",(-.012,.068,.0222),.0045,"WhitePrint")
    for r in range(3):
        for c in range(3):
            x=(c-1)*.013;y=.045-r*.015
            cylinder("Numeric remote key",(x,y,.021),.0043,.0018,"Rubber",vertices=24)
            text("Numeric key legend",str(r*3+c+1),(x,y-.0026,.022),.004,"WhitePrint")
    ring("Directional navigation ring",(0,-.015,.021),.014,.003,"Steel",segments=48)
    cylinder("Remote OK button",(0,-.015,.021),.0075,.002,"Rubber",vertices=32)
    text("OK key legend","OK",(0,-.0175,.0221),.0045,"WhitePrint")
    for x,label in ((-.012,"VOL"),(.012,"CH")):
        box("Volume / channel rocker",(x,-.054,.021),(.008,.026,.002),"Rubber",.003)
        text("Rocker legend",label,(x,-.075,.021),.0033,"WhitePrint")
        text("Increase legend","+",(x,-.049,.0222),.005,"WhitePrint")
        text("Decrease legend","-",(x,-.064,.0222),.005,"WhitePrint")
    box("Infrared window",(0,.089,.010),(.024,.002,.006),"Glass",.002)
    box("Battery door",(0,-.032,.0005),(.037,.086,.0008),"Graphite",.005)
    for i in range(4): box("Battery door thumb grip",(0,-.064+i*.002,.0003),(.012,.0006,.0006),"Rubber",.0001)


def desk_lamp():
    cylinder("Task lamp weighted base",(0,0,.012),.087,.022,"Graphite",vertices=64,edge=.007)
    cylinder("Task lamp felt base",(0,0,.002),.080,.003,"FabricDark",vertices=64)
    cylinder("Lamp dimmer button",(.043,-.029,.024),.008,.001,"Aluminium",vertices=32)
    bar("Lower lamp arm",(0,.023,.032),(-.028,.057,.245),.008,"Aluminium")
    cylinder("Lower pivot",(0,.023,.037),.014,.022,"Graphite",axis=(1,0,0))
    cylinder("Elbow pivot",(-.028,.057,.245),.016,.025,"Graphite",axis=(1,0,0))
    bar("Upper lamp arm",(-.028,.057,.245),(0,-.115,.393),.008,"Aluminium")
    cylinder("Shade tilt joint",(0,-.115,.390),.012,.035,"Graphite",axis=(1,0,0))
    box("Task lamp light head",(0,-.145,.410),(.165,.087,.032),"Graphite",.014,rot=(.15,0,0))
    box("Task lamp opal diffuser",(0,-.147,.393),(.147,.068,.002),"WhitePrint",.009,rot=(.15,0,0))
    vents("Head heat fin",(0,-.139,.426),13,.010,.060,.0012,"top")
    tube("Lamp arm braided flex",[(.010,.026,.035),(-.018,.061,.232),(-.018,.049,.253),(.011,-.109,.391)],.0018,"Rubber")
    tube("Lamp base power lead",[(0,.087,.009),(.013,.112,.004),(.058,.121,.004),(.088,.099,.004)],.0025,"Rubber")
    for x,y,z in ((.013,.023,.037),(-.014,.057,.245),(.018,-.115,.390)):
        screw("Lamp articulated pivot",(x,y,z),.004,axis=(1,0,0))


def clip_light():
    box("Clamp upper jaw",(0,0,.034),(.058,.070,.012),"Graphite",.007)
    box("Clamp lower jaw",(0,.007,.009),(.054,.060,.012),"Graphite",.006,rot=(.12,0,0))
    for z in (.016,.027): box("Clamp protective pad",(0,-.013,z),(.045,.039,.003),"Rubber",.002)
    cylinder("Clamp hinge axis",(0,.029,.022),.009,.060,"Steel",axis=(1,0,0))
    for i in range(6): ring("Clamp torsion spring",(-.014+i*.004,.028,.022),.010,.0014,"Steel",axis=(1,0,0),segments=24)
    tube("Flexible task-light gooseneck",[(0,.022,.040),(0,.030,.090),(0,.010,.154),(0,-.061,.181)],.005,"Graphite")
    for i in range(15):
        z=.047+i*.004
        ring("Gooseneck wrapped sleeve",(0,.023+(z-.047)*.18,z),.0052,.00035,"Steel",segments=20)
    box("Clip light rounded head",(0,-.076,.185),(.060,.054,.020),"Graphite",.009,rot=(.3,0,0))
    box("Clip light opal diffuser",(0,-.079,.175),(.049,.044,.002),"WhitePrint",.007,rot=(.3,0,0))
    cylinder("Light touch switch",(0,-.074,.196),.006,.001,"Aluminium",vertices=24)
    port("Clip light charging socket",(0,.035,.036),.009,.003,"back")


def handheld_radio():
    box("Radio rugged core",(0,0,.071),(.060,.038,.136),"Graphite",.012)
    box("Rubber rear grip",(0,.020,.069),(.052,.008,.116),"Rubber",.010)
    box("Radio front inset",(0,-.020,.079),(.045,.002,.095),"Graphite",.006)
    box("Radio LCD bezel",(0,-.022,.104),(.038,.003,.032),"Steel",.003)
    box("Radio green LCD",(0,-.024,.104),(.033,.001,.026),"Teal",.002)
    text("Radio channel","CH 08",(0,-.0248,.106),.006,"WhitePrint",(PI/2,0,0))
    text("Radio frequency","446.093",(0,-.0248,.096),.0036,"WhitePrint",(PI/2,0,0))
    for i in range(6): box("Radio speaker slot",(0,-.022,.061+i*.004),(.033,.0006,.0016),"Rubber",.0006)
    for x in (-.014,0,.014):
        box("Radio function key",(x,-.022,.041),(.010,.003,.010),"Rubber",.002)
    cylinder("Radio volume knob",(.015,0,.144),.007,.015,"Rubber",vertices=32)
    for i in range(16):
        a=2*PI*i/16
        bar("Volume knob knurl",(.015+.007*math.cos(a),.007*math.sin(a),.140),
            (.015+.007*math.cos(a),.007*math.sin(a),.150),.0005,"Graphite",vertices=6)
    cylinder("Antenna socket",(-.017,0,.145),.006,.016,"Steel")
    cylinder("Flexible radio antenna",(-.017,0,.190),.0035,.080,"Rubber",vertices=32,edge=.001)
    ellipsoid("Antenna rounded tip",(-.017,0,.230),(.0035,.0035,.0035),"Rubber",segments=24,rings=12)
    box("Push-to-talk side switch",(-.031,0,.094),(.003,.021,.032),"Teal",.004)
    box("Rear spring belt clip",(0,.027,.082),(.025,.006,.079),"Graphite",.004,rot=(.05,0,0))
    for x in (-.021,.021):
        for z in (.024,.127): screw("Radio captive screw",(x,-.0205,z),.0018,axis=(0,-1,0))


def monitor():
    # Inventory specifically excludes a separate stand or cabinet.
    box("Display rear shell",(0,0,.181),(.610,.039,.360),"Graphite",.011)
    box("Display metal perimeter",(0,-.020,.183),(.611,.005,.358),"Aluminium",.004)
    box("Display bezel",(0,-.0231,.184),(.608,.001,.355),"Graphite",.003)
    display("Monitor workspace",(0,-.0239,.187),.588,.329)
    box("Monitor lower chin",(0,-.024,.010),(.602,.001,.017),"Graphite",.003)
    cylinder("Power pilot",(.274,-.0248,.010),.0014,.0003,"Teal",axis=(0,-1,0),vertices=16)
    box("Rear electronics pod",(0,.024,.160),(.298,.009,.205),"Graphite",.017)
    vents("Rear display cooling",(0,.029,.231),40,.006,.030,.002,"front")
    for x in (-.050,.050):
        for z in (.130,.230):
            cylinder("VESA threaded mounting boss",(x,.029,z),.004,.002,"Steel",axis=(0,1,0),vertices=24)
            cylinder("VESA thread recess",(x,.0303,z),.0024,.0005,"Rubber",axis=(0,1,0),vertices=16)
    for x in (-.105,-.070,-.035):
        box("Rear input metal socket",(x,.030,.090),(.024,.002,.010),"Steel",.001)
        box("Rear input recess",(x,.0312,.090),(.021,.001,.007),"Rubber",.0005)
    for x in (.084,.103,.122): cylinder("Rear control key",(x,.030,.085),.004,.002,"Rubber",axis=(0,1,0),vertices=24)
    text("Display rear port labels","DP  HDMI  USB",(-.064,.0315,.076),.005,"WhitePrint",(PI/2,0,PI))


def computer_tower():
    feet(.155,.339,z=.007,radius=.014)
    box("PC steel chassis",(0,0,.231),(.204,.425,.437),"Graphite",.008)
    box("PC anodised front panel",(0,-.215,.231),(.210,.007,.438),"Aluminium",.007)
    box("PC mesh front inset",(0,-.219,.240),(.168,.001,.347),"FabricDark",.005)
    # Fine mesh is in the shared material; structural intake ribs are modelled.
    for i in range(22): box("Front vertical intake rib",((i-10.5)*.007,-.221,.240),(.0012,.002,.326),"Graphite",.0003)
    for x in (-.104,.104): box("Case removable side panel",(x,.002,.234),(.004,.408,.424),"Graphite",.004)
    box("Top IO inset",(0,-.153,.450),(.132,.072,.002),"Graphite",.006)
    cylinder("PC power button",(-.043,-.155,.452),.008,.002,"Steel",vertices=32)
    for x in (-.012,.014): box("Top USB socket",(x,-.155,.452),(.012,.005,.001),"Rubber",.001)
    cylinder("Top audio jack",(.043,-.155,.452),.003,.001,"Rubber",vertices=24)
    vents("Top radiator slots",(0,.044,.450),22,.007,.178,.0025,"top")
    box("Rear motherboard IO surround",(-.049,.214,.303),(.082,.002,.142),"Steel",.003)
    for x in (-.072,-.035):
        for zz in (.248,.272,.296,.320,.344):
            box("Rear IO socket",(x,.2155,zz),(.013,.001,.006),"Rubber",.0007)
    cylinder("Rear fan grille field",(.047,.214,.320),.048,.002,"Rubber",axis=(0,1,0),vertices=64)
    for r in (.016,.026,.036,.046): ring("Rear fan safety grille",(.047,.216,.320),r,.001,"Steel",axis=(0,1,0),segments=48)
    for zz in (.164,.181,.198): box("Expansion card bracket",(0,.215,zz),(.159,.002,.013),"Steel",.001)
    box("Power supply ventilation",(0,.215,.079),(.161,.002,.091),"Rubber",.003)
    for i in range(12): box("Power supply slots",(-.035+(i-5.5)*.006,.217,.079),(.002,.001,.063),"Steel",.0004)
    box("IEC power socket",(.054,.217,.079),(.028,.002,.019),"Graphite",.002)
    for x in (-.089,.089):
        for z in (.034,.423): screw("PC side captive thumbscrew",(x,.215,z),.003,axis=(0,1,0))


def fdm_printer():
    feet(.330,.319,z=.010,radius=.014)
    box("FDM printer steel base",(0,.007,.048),(.414,.397,.077),"Graphite",.010)
    for x in (-.181,.181):
        box("FDM Z aluminium extrusion",(x,.046,.271),(.032,.036,.394),"Aluminium",.002)
        for dx in (-.009,.009): box("Extrusion T-slot",(x+dx,.026,.271),(.004,.001,.383),"Graphite",.0005)
        bar("Z linear rail",(x,.016,.102),(x,.016,.436),.004,"Steel")
        bar("Z lead screw",(x-.017,.050,.099),(x-.017,.050,.441),.0035,"Steel")
        cylinder("Z lead screw coupling",(x-.017,.050,.106),.007,.024,"Aluminium")
        box("Z axis stepper motor",(x-.017,.050,.080),(.043,.043,.036),"Graphite",.003)
        for zz in (.115,.423): screw("Frame assembly bolt",(x,.026,zz),.003,axis=(0,-1,0))
    box("Top extrusion crossmember",(0,.046,.456),(.394,.036,.028),"Aluminium",.002)
    box("Top member channel",(0,.026,.456),(.376,.001,.006),"Graphite",.0007)
    for y in (-.128,.135): box("Y rail mount",(0,y,.097),(.300,.025,.021),"Graphite",.003)
    for x in (-.064,.064): bar("Y carriage steel shaft",(x,-.173,.104),(x,.178,.104),.005,"Steel")
    box("Y belt",(0,.012,.103),(.006,.333,.002),"Rubber",.0005)
    box("Heated bed aluminium carrier",(0,-.027,.127),(.269,.262,.007),"Aluminium",.002)
    box("Removable textured build plate",(0,-.027,.132),(.261,.258,.003),"Graphite",.001)
    box("Build sheet front pull tab",(0,-.164,.132),(.043,.018,.003),"Steel",.002)
    for x in (-.106,.106):
        for y in (-.132,.078):
            cylinder("Bed levelling thumbwheel",(x,y,.115),.014,.007,"Graphite",vertices=32)
            cylinder("Bed spring",(x,y,.122),.004,.012,"Steel",vertices=20)
    box("X gantry extrusion",(0,.001,.295),(.378,.027,.025),"Aluminium",.002)
    bar("X guide shaft",(-.162,-.017,.305),(.162,-.017,.305),.004,"Steel")
    box("X timing belt",(0,-.014,.284),(.353,.003,.006),"Rubber",.0005)
    box("Print-head carrier",(-.046,-.022,.295),(.076,.010,.071),"Steel",.003)
    box("Extruder fan shroud",(-.046,-.059,.284),(.061,.060,.068),"Graphite",.008)
    cylinder("Extruder axial fan",(-.046,-.090,.285),.019,.002,"Rubber",axis=(0,-1,0),vertices=40)
    for r in (.008,.014,.019): ring("Extruder fan safety ring",(-.046,-.092,.285),r,.001,"Steel",axis=(0,-1,0),segments=32)
    for x in (-.071,-.021):
        for z in (.260,.311): screw("Extruder enclosure screw",(x,-.090,z),.0017,axis=(0,-1,0))
    cylinder("Hotend heatsink",(-.046,-.061,.249),.009,.022,"Aluminium",vertices=32)
    for zz in (.240,.244,.248,.252): ring("Hotend heatbreak fin",(-.046,-.061,zz),.010,.001,"Aluminium",segments=32)
    cylinder("Brass nozzle hex",(-.046,-.061,.232),.006,.009,"Brass",vertices=6)
    bpy.ops.mesh.primitive_cone_add(vertices=32,radius1=.001,radius2=.005,depth=.008,location=(-.046,-.061,.224))
    finish(bpy.context.object,"Precision extrusion nozzle","Brass")
    tube("Extruder flexible harness",[(-.046,-.008,.327),(-.030,.060,.421),(.095,.087,.431),(.174,.081,.333),(.174,.084,.105)],.006,"FabricDark")
    tube("Filament guide tube",[(-.046,-.025,.326),(-.065,-.015,.402),(-.128,.074,.439),(-.150,.136,.343)],.0022,"IvoryPlastic")
    # A rear-mounted vertical reel remains inside the base footprint and
    # overall top extrusion; the FDM and resin equipment are visibly distinct.
    cylinder("Filament spool spindle",(-.103,.151,.318),.008,.079,"Steel",axis=(1,0,0))
    for xx in (-.144,-.092): cylinder("Filament reel flange",(xx,.151,.318),.071,.004,"Graphite",axis=(1,0,0),vertices=64)
    cylinder("Wound filament",(-.118,.151,.318),.065,.045,"Teal",axis=(1,0,0),vertices=64)
    for i in range(18): ring("Filament winding",(-.139+i*.0025,.151,.318),.065,.00065,"Teal",axis=(1,0,0),segments=48)
    box("Printer front screen bezel",(.122,-.195,.059),(.123,.010,.060),"Graphite",.004)
    display("FDM status screen",(.110,-.201,.064),.083,.042)
    cylinder("Printer control wheel",(.163,-.203,.054),.012,.005,"Aluminium",axis=(0,-1,0),vertices=40)
    text("FDM base label","FDM  /  220",(-.125,-.193,.058),.007,"WhitePrint",(PI/2,0,0))


def resin_printer():
    feet(.168,.183,z=.005,radius=.012)
    box("Resin printer base",(0,0,.059),(.230,.250,.110),"Graphite",.013)
    box("Resin printer deck",(0,0,.116),(.223,.243,.008),"Aluminium",.006)
    box("Resin UV light aperture",(0,-.020,.121),(.131,.091,.003),"Display",.002)
    # Open-topped vat walls and actual build assembly inside transparent cover.
    for x in (-.079,.079): box("Resin vat side",(x,-.020,.139),(.010,.141,.031),"Graphite",.003)
    for y in (-.085,.045): box("Resin vat end",(0,y,.139),(.153,.010,.031),"Graphite",.003)
    box("Vat resin surface",(0,-.020,.135),(.145,.118,.002),"AmberGlass",.001)
    for x in (-.090,.090):
        cylinder("Vat retaining screw",(x,-.015,.154),.007,.022,"Steel",vertices=32)
        cylinder("Vat screw knurled grip",(x,-.015,.166),.010,.009,"Graphite",vertices=32)
    box("Resin Z column",(0,.077,.269),(.049,.040,.292),"Aluminium",.003)
    for x in (-.016,.016): bar("Resin Z precision rail",(x,.053,.138),(x,.053,.397),.004,"Steel")
    bar("Resin Z leadscrew",(0,.048,.132),(0,.048,.404),.003,"Steel")
    box("Resin build carriage",(0,.043,.306),(.068,.017,.053),"Graphite",.004)
    box("Build platform support arm",(0,-.001,.293),(.043,.100,.026),"Aluminium",.004)
    cylinder("Platform levelling ball",(0,-.041,.272),.013,.023,"Steel")
    box("Resin removable build platform",(0,-.031,.256),(.137,.089,.015),"Aluminium",.003)
    cylinder("Platform clamp knob",(0,-.006,.316),.010,.012,"Graphite",vertices=32)
    # Separate walls avoid a closed amber solid volume, with 2 mm wall thickness.
    for x in (-.111,.111): box("Amber UV cover side",(x,0,.281),(.002,.235,.320),"AmberGlass",.001)
    for y in (-.117,.117): box("Amber UV cover face",(0,y,.281),(.220,.002,.320),"AmberGlass",.001)
    box("Amber UV cover roof",(0,0,.443),(.224,.238,.004),"AmberGlass",.002)
    box("UV cover seating gasket",(0,0,.122),(.226,.243,.004),"Rubber",.003)
    display("Resin touch display",(0,-.126,.061),.128,.057)
    cylinder("Resin printer power button",(.090,-.127,.058),.007,.002,"Steel",axis=(0,-1,0))
    vents("Resin base side cooling",(.115,0,.054),11,.012,.037,.003,"side")
    port("Resin printer USB",(-.092,-.126,.046),.014,.005)
    text("Resin safety label","UV  /  RESIN",(0,.126,.050),.006,"WhitePrint",(PI/2,0,PI))


def coffee_machine():
    feet(.161,.236,z=.006,radius=.011)
    box("Espresso machine chassis",(0,.023,.163),(.218,.285,.308),"Graphite",.017)
    box("Espresso brushed fascia",(0,-.122,.206),(.207,.008,.214),"Aluminium",.008)
    box("Espresso brewing recess",(0,-.128,.137),(.166,.011,.134),"Rubber",.009)
    box("Stainless drip tray well",(0,-.112,.035),(.198,.126,.038),"Steel",.006)
    for i in range(15): box("Drip tray removable grille bar",((i-7)*.011,-.124,.055),(.003,.101,.002),"Aluminium",.0007)
    box("Top cup warmer",(0,.017,.318),(.199,.262,.006),"Steel",.006)
    for i in range(12): box("Cup warmer vent",((i-5.5)*.014,.024,.3215),(.003,.171,.0005),"Graphite",.001)
    cylinder("Group-head chrome body",(-.027,-.139,.198),.027,.044,"Steel",axis=(0,0,1),vertices=48)
    cylinder("Portafilter basket",(-.027,-.145,.177),.029,.019,"Aluminium",vertices=48)
    tube("Portafilter handle stem",[(-.024,-.144,.173),(-.011,-.176,.173),(.009,-.205,.173)],.007,"Steel")
    ellipsoid("Portafilter ergonomic handle",(.027,-.231,.175),(.015,.045,.013),"Graphite")
    for x in (-.037,-.017):
        tube("Twin espresso spout",[(x,-.144,.168),(x,-.148,.159),(x,-.158,.157)],.004,"Steel")
    cylinder("Steam control dial",(.088,-.112,.253),.014,.014,"Graphite",axis=(1,0,0))
    tube("Steam wand stainless tube",[(.080,-.133,.221),(.086,-.162,.200),(.097,-.178,.130),(.084,-.189,.095)],.0033,"Steel")
    cylinder("Steam wand cool grip",(.096,-.176,.142),.0055,.032,"Rubber",axis=(.15,-.08,1))
    cylinder("Steam nozzle",(.084,-.189,.096),.005,.013,"Steel",axis=(.3,.2,1))
    for x in (-.062,-.015,.032):
        cylinder("Brew selector button",(x,-.128,.281),.010,.002,"Graphite",axis=(0,-1,0),vertices=32)
        ring("Selector indicator ring",(x,-.1297,.281),.0085,.00065,"Teal",axis=(0,-1,0),segments=32)
    cylinder("Brew pressure gauge rim",(-.009,-.129,.239),.018,.003,"Steel",axis=(0,-1,0))
    cylinder("Brew pressure gauge dial",(-.009,-.131,.239),.016,.0005,"IvoryPlastic",axis=(0,-1,0))
    bar("Pressure gauge pointer",(-.009,-.1317,.239),(-.001,-.1317,.248),.0007,"Graphite",vertices=8)
    for i in range(9):
        a=-.3+3.7*i/8
        box("Pressure gauge marker",(-.009+.013*math.cos(a),-.1315,.239+.013*math.sin(a)),(.001,.0003,.002),"Graphite",.0001)
    box("Rear removable water reservoir",(0,.156,.176),(.176,.017,.246),"Glass",.006)
    box("Water reservoir lid",(0,.155,.303),(.180,.026,.008),"Graphite",.004)
    for zz in (.105,.155,.205,.255):
        box("Water reservoir scale",(.061,.166,zz),(.023,.0004,.001),"WhitePrint",.0002)


def sewing_machine():
    feet(.310,.126,z=.003,radius=.010)
    box("Sewing machine lower bed",(0,0,.025),(.398,.178,.044),"IvoryPlastic",.016)
    box("Sewing machine bed seam",(0,0,.044),(.393,.172,.0015),"Aluminium",.006)
    # Curved single-piece outer shell with an actual open throat. A shaped
    # profile replaces the crude three-cuboid machine silhouette.
    profile=[(-.176,.157),(-.177,.196),(-.170,.257),(-.152,.283),(-.124,.294),
        (.131,.294),(.167,.277),(.184,.245),(.188,.058),(.102,.058),
        (.100,.176),(.091,.194),(.070,.204),(-.098,.204),(-.116,.186),(-.121,.157)]
    outline_solid("Sewing machine continuous curved shell",profile,.127,"IvoryPlastic",center_y=.012,radius=.014)
    box("Right control column face",(.139,-.054,.158),(.067,.003,.164),"IvoryPlastic",.009)
    box("Needle housing front cap",(-.146,-.057,.205),(.061,.005,.131),"IvoryPlastic",.013)
    cylinder("Hand wheel",(.193,.016,.215),.043,.024,"Graphite",axis=(1,0,0),vertices=64,edge=.004)
    cylinder("Hand wheel inset",(.206,.016,.215),.030,.002,"IvoryPlastic",axis=(1,0,0),vertices=48)
    cylinder("Stitch selector dial",(.138,-.058,.181),.022,.009,"Graphite",axis=(0,-1,0),vertices=48)
    cylinder("Stitch selector face",(.138,-.063,.181),.018,.001,"Aluminium",axis=(0,-1,0),vertices=48)
    for i in range(12):
        a=2*PI*i/12
        text("Stitch setting",str(i+1),(.138+.027*math.cos(a),-.057,.178+.027*math.sin(a)),.003,"Graphite",(PI/2,0,0))
    box("Stitch LCD surround",(.138,-.059,.242),(.047,.004,.033),"Graphite",.004)
    box("Stitch LCD",(.138,-.062,.242),(.039,.001,.024),"Display",.002)
    text("Stitch digital setting","03  2.5",(.138,-.063,.239),.005,"WhitePrint",(PI/2,0,0))
    box("Reverse stitch paddle",(.139,-.060,.116),(.031,.008,.019),"Graphite",.004)
    # Stitch plate and feed dogs expose the mechanism in the open throat.
    box("Stainless needle plate",(-.115,-.013,.049),(.115,.108,.003),"Steel",.004)
    for x in (-.146,-.127):
        for j in range(7): box("Feed dog tooth",(x,-.024+j*.006,.051),(.006,.002,.0015),"Graphite",.0004)
    cylinder("Needle bar",(-.137,-.008,.104),.003,.102,"Steel",vertices=24)
    bar("Sewing needle",(-.137,-.008,.068),(-.137,-.008,.050),.0005,"Steel",vertices=12)
    cylinder("Presser bar",(-.113,.003,.100),.003,.092,"Steel",vertices=24)
    box("Presser foot",(-.124,-.010,.055),(.029,.022,.002),"Steel",.001)
    box("Presser foot slot",(-.136,-.013,.0562),(.004,.010,.0004),"Graphite",.0003)
    box("Bobbin access cover",(-.060,-.015,.051),(.040,.065,.001),"Glass",.003)
    cylinder("Visible bobbin",(-.060,-.015,.049),.013,.003,"Teal",vertices=32)
    bar("Thread spool pin",(.083,.029,.296),(.083,.029,.335),.002,"Steel")
    cylinder("Cotton thread spool",(.083,.029,.316),.014,.029,"Teal",vertices=48)
    for z in (.300,.332): cylinder("Thread spool cap",(.083,.029,z),.017,.003,"IvoryPlastic",vertices=40)
    for i in range(11): ring("Cotton winding",(.083,.029,.302+i*.0026),.0142,.00035,"Teal",segments=40)
    tube("Upper thread path",[(.083,.029,.328),(.030,.026,.305),(-.029,-.039,.293),(-.092,-.061,.265),
         (-.108,-.061,.203),(-.137,-.011,.104),(-.137,-.008,.060)],.00024,"WhitePrint",resolution=2)
    cylinder("Thread tension dial",(-.090,-.059,.262),.010,.008,"Steel",axis=(0,-1,0))
    for x in (-.157,.146): screw("Sewing shell fixing",(x,.077,.111),.002,axis=(0,1,0))
    box("Accessory drawer release",(-.091,-.089,.025),(.033,.002,.008),"Graphite",.002)
    text("Machine stitch guide","01  02  03  04  05",(-.018,-.054,.260),.006,"Graphite",(PI/2,0,0))


def guitar():
    # Original auditorium acoustic body silhouette. The outline is sampled
    # from smooth Bezier segments, with narrower waist and curved shoulders.
    def bezier(a,b,c,d,count=12):
        return [((1-t)**3*a[0]+3*(1-t)**2*t*b[0]+3*(1-t)*t*t*c[0]+t**3*d[0],
                 (1-t)**3*a[1]+3*(1-t)**2*t*b[1]+3*(1-t)*t*t*c[1]+t**3*d[1]) for t in [i/count for i in range(count)]]
    half=[]
    segments=[((0,.012),(.142,.001),(.201,.075),(.185,.172)),
        ((.185,.172),(.175,.245),(.116,.269),(.119,.305)),
        ((.119,.305),(.112,.341),(.181,.365),(.151,.430)),
        ((.151,.430),(.127,.476),(.054,.481),(.027,.467))]
    for seg in segments: half.extend(bezier(*seg))
    half.append((.027,.467))
    outline=half+[(-x,z) for x,z in reversed(half[:-1])]
    body=outline_solid("Acoustic guitar walnut rim and back",outline,.111,"Walnut",center_y=.007,radius=.007)
    soundboard=outline_solid("Solid spruce soundboard",[(x*.985,z+.001) for x,z in outline],.004,"Oak",center_y=-.051,radius=.001)
    # Actual aperture through the soundboard and front of resonant cavity.
    cutter=cylinder("Temporary soundhole cutter",(0,-.053,.344),.046,.016,None,axis=(0,-1,0),vertices=64,edge=0)
    apply_boolean(soundboard,cutter)
    cutter=cylinder("Temporary resonant body aperture",(0,-.049,.344),.045,.015,None,axis=(0,-1,0),vertices=64,edge=0)
    apply_boolean(body,cutter)
    cylinder("Dark resonant cavity",(0,-.046,.344),.044,.0006,"Rubber",axis=(0,-1,0),vertices=64)
    for r in (.047,.050,.053): ring("Inlaid soundhole rosette",(0,-.054,.344),r,.0008,"Walnut" if r != .05 else "IvoryPlastic",axis=(0,-1,0),segments=72)
    # Binding follows the full non-circular body outline, including its waist.
    tube("Soundboard maple binding",[(x*.984,-.054,z+.001) for x,z in outline],.0015,"IvoryPlastic",cyclic=True,resolution=2)
    tube("Back maple binding",[(x*.984,.063,z+.001) for x,z in outline],.0014,"IvoryPlastic",cyclic=True,resolution=2)
    outline_solid("Neck heel",[(-.027,.425),(.027,.425),(.026,.505),(.022,.538),(-.022,.538)],.067,"Walnut",center_y=-.010,radius=.007)
    outline_solid("Guitar neck",[(-.027,.458),(.027,.458),(.022,.905),(-.022,.905)],.026,"Walnut",center_y=-.027,radius=.007)
    outline_solid("Ebony fretboard",[(-.027,.423),(.027,.423),(.022,.902),(-.022,.902)],.005,"Graphite",center_y=-.045,radius=.0008)
    # Frets use equal-tempered distances, with correct closer spacing toward body.
    nutz=.902;scale=.650
    for fret in range(1,21):
        zz=nutz-scale*(1-2**(-fret/12))
        width=.044+(.054-.044)*(nutz-zz)/.480
        bar("Fret %02d"%fret,(-width/2,-.048,zz),(width/2,-.048,zz),.0007,"Steel",vertices=10)
        if fret in (3,5,7,9,12,15,17):
            for x in ((-.007,.007) if fret==12 else (0,)):
                cylinder("Pearl position marker",(x,-.0482,zz+.010),.002,.0005,"IvoryPlastic",axis=(0,-1,0),vertices=20)
    outline_solid("Angled guitar headstock",[(-.022,.900),(.022,.900),(.031,.928),(.030,1.025),(.018,1.043),(-.025,1.039),(-.032,1.023),(-.032,.930)],.018,"Walnut",center_y=-.008,radius=.003)
    box("Guitar nut",(0,-.049,.902),(.046,.006,.006),"IvoryPlastic",.0005)
    box("Rosewood bridge",(0,-.057,.252),(.145,.012,.030),"Walnut",.008)
    box("Compensated bridge saddle",(0,-.064,.260),(.065,.003,.003),"IvoryPlastic",.0003,rot=(0,.025,0))
    for j in range(6):
        x=(j-2.5)*.0081
        cylinder("Bridge pin",(x,-.064,.247),.0028,.004,"Graphite",axis=(0,-1,0),vertices=20)
        string_radius=.00013+j*.00005
        tube("Guitar string %d"%(j+1),[(x,-.066,.249),(x,-.066,.260),(x*.90,-.052,.902),
             ((-.020 if j<3 else .020),-.020,.936+(j%3)*.035)],string_radius,"Steel",resolution=2)
    for side in (-1,1):
        for i in range(3):
            zz=.936+i*.035
            cylinder("Tuning machine capstan",(side*.020,-.021,zz),.003,.013,"Steel",axis=(0,-1,0),vertices=24)
            cylinder("Tuner threaded washer",(side*.020,-.019,zz),.005,.001,"Aluminium",axis=(0,-1,0),vertices=24)
            bar("Tuner winding shaft",(side*.025,.0,zz),(side*.043,.0,zz),.002,"Steel")
            ellipsoid("Tuning machine button",(side*.046,0,zz),(.006,.004,.011),"IvoryPlastic",segments=24,rings=12)
    # Pickguard and bottom strap pin complete the frequently visible surfaces.
    outline_solid("Tortoise-style pickguard",[(.018,.287),(.075,.280),(.099,.310),(.097,.357),(.067,.390),(.050,.386),(.060,.349),(.040,.306)],.0008,"Walnut",center_y=-.054,radius=.001)
    cylinder("Bottom strap end pin",(0,.010,.009),.005,.013,"Steel",vertices=24)


BUILDERS={33:laptop,34:keyboard_mouse,35:headphones,36:lambda:mobile_device(False),
          37:lambda:mobile_device(True),38:speaker,39:microphone,40:webcam,41:controller,
          42:console,43:camera,44:docking_station,45:charging_cable,46:power_strip,
          47:remote_control,48:desk_lamp,49:clip_light,50:handheld_radio,
          88:monitor,89:computer_tower,90:fdm_printer,91:resin_printer,
          92:coffee_machine,93:sewing_machine,94:guitar}


def build(number,variant="default"):
    """Build one identified inventory item; the caller owns scene reset/export."""
    if number not in BUILDERS:
        raise ValueError("Electronics recipe does not own checklist item %r"%number)
    if number == 33:
        laptop(variant)
    else:
        if variant != "default":
            raise ValueError("Unsupported equipment variant %s for %s"%(variant,number))
        BUILDERS[number]()
