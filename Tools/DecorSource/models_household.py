"""Original NEOSPACE household collection, authored in metres, Blender Z up.

Every numbered recipe is editable source geometry. The publishing runner owns
export, shared PBR materials, UV packing, review status and library registration.
No external model, photograph, brand mark, or stock geometry is used.
"""
import json
import math
import random
from pathlib import Path
import bpy
import bmesh
from mathutils import Vector

try:
    import decor_geometry as G
except ImportError:
    G = None

PI = math.pi
MATTRESS_SIZES = json.loads(Path(__file__).with_name('mattress-sizes.json').read_text(encoding='utf-8'))['Sizes']
MATTRESS_SIZE_BY_ID = {size['Id']: size for size in MATTRESS_SIZES}
VARIANTS = {
    1: ['default', 'open'],
    6: ['default', 'hanging'],
    10: ['default', 'single', 'king'],
    12: ['default', 'draped'],
    13: ['default', 'rolled'],
    21: ['default', 'takeaway'],
    25: ['default', 'bowl'],
    29: ['default', 'snack', 'ingredient'],
    87: [size['Id'] for size in MATTRESS_SIZES if size['Id'] != 'default'],
}


def material(key):
    if G is not None:
        for function in ('material', 'mat', 'get_material'):
            getter = getattr(G, function, None)
            if callable(getter):
                return getter(key)
    existing = bpy.data.materials.get(key)
    if existing:
        return existing
    result = bpy.data.materials.new(key)
    result.use_nodes = True
    return result


def finish(obj, key, smooth=False):
    obj.data.materials.append(material(key))
    if smooth and hasattr(obj.data, 'polygons'):
        for face in obj.data.polygons:
            face.use_smooth = True
    return obj


def mesh(name, vertices, faces, key, smooth=True):
    data = bpy.data.meshes.new(name + '_mesh')
    data.from_pydata(vertices, [], faces)
    data.update()
    obj = bpy.data.objects.new(key + '__' + name, data)
    bpy.context.collection.objects.link(obj)
    return finish(obj, key, smooth)


def spherical_uv(obj, segments, rings, repeat_u=1.0, repeat_v=1.0):
    """Continuous authored UVs keep organic surfaces free of box-projection seams."""
    uv=obj.data.uv_layers.new(name='AuthoredUV')
    for face in obj.data.polygons:
        values=[]
        for li in face.loop_indices:
            vertex=obj.data.loops[li].vertex_index
            values.append((li,(vertex%segments)/segments,(vertex//segments)/rings))
        wraps=max(v[1] for v in values)-min(v[1] for v in values)>.5
        for li,u,v in values:
            if wraps and u<.5:u+=1
            uv.data[li].uv=(u*repeat_u,v*repeat_v)


def apply_modifier(obj, modifier):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    obj.select_set(False)


def bevel(obj, amount, segments=3):
    modifier = obj.modifiers.new('Machined / sewn edge radius', 'BEVEL')
    modifier.width = amount
    modifier.segments = segments
    apply_modifier(obj, modifier)
    return obj


def box(name, size, location, key, radius=0.002, rotation=None):
    bpy.ops.mesh.primitive_cube_add(size=1, location=location)
    obj = bpy.context.object
    obj.name = key + '__' + name
    obj.dimensions = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if radius:
        bevel(obj, min(radius, min(size) * 0.45), 3)
    finish(obj, key)
    if rotation:
        obj.rotation_euler = rotation
    return obj


def sphere(name, radii, location, key, segments=40, rings=20):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, radius=1, location=location)
    obj = bpy.context.object
    obj.name = key + '__' + name
    obj.scale = radii
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    finish(obj, key, True)
    return obj


def lathe(name, profile, key, location=(0, 0, 0), segments=64):
    vertices, rings, faces = [], [], []
    for radius, z in profile:
        if radius == 0:
            rings.append([len(vertices)])
            vertices.append((location[0], location[1], z + location[2]))
        else:
            current = []
            for i in range(segments):
                angle = i * 2 * PI / segments
                current.append(len(vertices))
                vertices.append((location[0] + radius * math.cos(angle), location[1] + radius * math.sin(angle), z + location[2]))
            rings.append(current)
    for first, second in zip(rings, rings[1:]):
        if len(first) == len(second) == 1:
            continue
        for i in range(segments):
            j = (i + 1) % segments
            if len(first) == 1:
                faces.append((first[0], second[j], second[i]))
            elif len(second) == 1:
                faces.append((first[i], first[j], second[0]))
            else:
                faces.append((first[i], first[j], second[j], second[i]))
    return mesh(name, vertices, faces, key)


def tube(name, points, radius, key, cyclic=False, resolution=3, smooth=True):
    data = bpy.data.curves.new(name, 'CURVE')
    data.dimensions = '3D'
    data.resolution_u = 12
    data.bevel_depth = radius
    data.bevel_resolution = min(resolution, 0 if radius < .0008 else 1 if radius < .0016 else resolution)
    data.use_fill_caps = True
    # Dense paths already sample the intended surface. Treating every sample as a
    # Bezier anchor multiplies the triangles without changing the silhouette.
    if smooth and 2 < len(points) <= 16:
        spline = data.splines.new('BEZIER')
        spline.bezier_points.add(len(points) - 1)
        for point, co in zip(spline.bezier_points, points):
            point.co = co
            point.handle_left_type = 'AUTO'
            point.handle_right_type = 'AUTO'
    else:
        spline = data.splines.new('POLY')
        spline.points.add(len(points) - 1)
        for point, co in zip(spline.points, points):
            point.co = (*co, 1)
    spline.use_cyclic_u = cyclic
    obj = bpy.data.objects.new(key + '__' + name, data)
    bpy.context.collection.objects.link(obj)
    return finish(obj, key)


def rod(name, a, b, radius, key, segments=32, radius_end=None):
    delta = Vector(b) - Vector(a)
    bpy.ops.mesh.primitive_cone_add(vertices=segments, radius1=radius, radius2=radius if radius_end is None else radius_end, depth=delta.length, location=(Vector(a) + Vector(b)) / 2)
    obj = bpy.context.object
    obj.name = key + '__' + name
    obj.rotation_euler = delta.to_track_quat('Z', 'Y').to_euler()
    finish(obj, key, True)
    bevel(obj, min(radius * .12, .0008), 2)
    return obj


def outline(name, coordinates, z, key, thickness=.0008):
    return tube(name, [(x, y, z) for x, y in coordinates], thickness, key, True)


def roundrect(width, depth, radius, count=8):
    result = []
    for cx, cy, angle in ((width / 2-radius, depth / 2-radius, 0), (-width / 2+radius, depth / 2-radius, PI/2), (-width / 2+radius, -depth / 2+radius, PI), (width / 2-radius, -depth / 2+radius, PI*1.5)):
        for i in range(count):
            t = angle + i * PI / (2 * count)
            result.append((cx + radius * math.cos(t), cy + radius * math.sin(t)))
    return result


def text(name, words, size, location, key, rotation=(0, 0, 0), align='CENTER'):
    data = bpy.data.curves.new(name, 'FONT')
    data.body = words
    data.size = size
    data.align_x = align
    data.align_y = 'CENTER'
    data.extrude = .00003
    obj = bpy.data.objects.new(key + '__' + name, data)
    bpy.context.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = rotation
    return finish(obj, key)


def pillow(name, width, depth, height, center, key='linen_ivory', seam_key='thread_ivory', power=.46, folds=.0008):
    """Sewn cushion with inflated panels, pinched welt and corner tension wrinkles."""
    vertices, faces = [], []
    segments, rows = 64, 14
    for side in (1, -1):
        offset = len(vertices)
        vertices.append((center[0], center[1], center[2] + side * height * .49))
        for j in range(1, rows + 1):
            r = j / rows
            for i in range(segments):
                theta = 2 * PI * i / segments
                ct, st = math.cos(theta), math.sin(theta)
                x = math.copysign(abs(ct)**power, ct) * width/2*r
                y = math.copysign(abs(st)**power, st) * depth/2*r
                bulge = height*.49*math.sqrt(max(0, 1-r**4))
                tension = folds*math.sin(theta*16+r*26)*(r**5)*(1-r)*9
                z = center[2]+side*(bulge+tension+height*.015)
                vertices.append((x+center[0], y+center[1], z))
        for i in range(segments):
            faces.append((offset, offset+1+i, offset+1+(i+1)%segments) if side == 1 else (offset, offset+1+(i+1)%segments, offset+1+i))
        for j in range(rows-1):
            a=offset+1+j*segments
            b=a+segments
            for i in range(segments):
                k=(i+1)%segments
                faces.append((a+i,b+i,b+k,a+k) if side==1 else (a+k,b+k,b+i,a+i))
    boundary_top=1+(rows-1)*segments
    boundary_bottom=1+rows*segments+1+(rows-1)*segments
    for i in range(segments):
        k=(i+1)%segments
        faces.append((boundary_top+i,boundary_bottom+i,boundary_bottom+k,boundary_top+k))
    body=mesh(name,vertices,faces,key)
    # Fabric is cut as two continuous panels. Per-face box projection changes
    # the weave direction abruptly across a puffed seam and produces checker
    # bands, so preserve the real pattern-piece coordinates in the export.
    uv=body.data.uv_layers.new(name='AuthoredUV')
    panel_faces=rows*segments*2
    perimeter=2*(width+depth)
    for face in body.data.polygons:
        if face.index<panel_faces:
            for li in face.loop_indices:
                point=body.data.vertices[body.data.loops[li].vertex_index].co
                uv.data[li].uv=((point.x-center[0])*5,(point.y-center[1])*5)
        else:
            samples=[]
            for li in face.loop_indices:
                vi=body.data.loops[li].vertex_index
                fraction=(vi-boundary_top if vi<boundary_bottom else vi-boundary_bottom)/segments
                samples.append((li,fraction,body.data.vertices[vi].co.z))
            wraps=max(v[1] for v in samples)-min(v[1] for v in samples)>.5
            for li,u,z in samples:
                if wraps and u<.5:u+=1
                uv.data[li].uv=(u*perimeter*5,(z-center[2])*5)
    seam=[]
    for i in range(segments):
        theta=2*PI*i/segments
        ct,st=math.cos(theta),math.sin(theta)
        seam.append((center[0]+math.copysign(abs(ct)**power,ct)*width/2,center[1]+math.copysign(abs(st)**power,st)*depth/2,center[2]))
    tube(name+'_continuous_welt',seam,min(.002,height*.025),seam_key,True,resolution=2)
    return body


def textile_panel(name, width, depth, z, key, origin=(0,0), drop=0, thickness=.003, amplitude=.004, frequency=5):
    """Hemmed cloth grid with smooth large folds and asymmetric fine wrinkles."""
    nx,ny=44,48
    vertices,faces=[],[]
    for j in range(ny+1):
        v=j/ny
        for i in range(nx+1):
            u=i/nx
            x=(u-.5)*width
            y=(v-.5)*depth
            hanging=max(0,(v-.52)/.48)
            zz=z-drop*(hanging**1.6)
            zz+=amplitude*(math.sin(u*2*PI*frequency+v*1.8)+.35*math.sin(v*31+u*9))
            zz+=amplitude*.4*math.cos(u*47+v*27)*abs(u-.5)*2
            vertices.append((x+origin[0],y+origin[1],zz))
    for j in range(ny):
        for i in range(nx):
            a=j*(nx+1)+i
            faces.append((a,a+1,a+nx+2,a+nx+1))
    obj=mesh(name,vertices,faces,key)
    uv=obj.data.uv_layers.new(name='AuthoredUV')
    for face in obj.data.polygons:
        for li in face.loop_indices:
            vi=obj.data.loops[li].vertex_index
            uv.data[li].uv=((vi%(nx+1))/nx*width*5,(vi//(nx+1))/ny*depth*5)
    solid=obj.modifiers.new('Woven thickness','SOLIDIFY'); solid.thickness=thickness
    apply_modifier(obj,solid)
    edge=[]
    edge += vertices[:nx+1]
    edge += [vertices[j*(nx+1)+nx] for j in range(1,ny+1)]
    edge += [vertices[ny*(nx+1)+i] for i in range(nx-1,-1,-1)]
    edge += [vertices[j*(nx+1)] for j in range(ny-1,0,-1)]
    tube(name+'_turned_hem',edge,thickness*.65,key,True,resolution=1)
    return obj


def book(opened=False):
    if opened:
        # Two page blocks bow from the recessed sewn gutter to their outer edges.
        for side in (-1,1):
            box('open_hardcover',(.212,.297,.003),(side*.107,0,.003),'book_sage',.001)
            nx,ny=22,20
            vertices,faces=[],[]
            for j in range(ny+1):
                y=-.141+j*.282/ny
                for i in range(nx+1):
                    u=i/nx
                    x=side*(.004+.196*u)
                    z=.012+.017*math.sin(PI*u*.9)+.003*(1-u)
                    vertices.append((x,y,z))
            for j in range(ny):
                for i in range(nx):
                    a=j*(nx+1)+i
                    faces.append((a,a+1,a+nx+2,a+nx+1) if side==1 else (a+nx+1,a+nx+2,a+1,a))
            obj=mesh('curved_open_page',vertices,faces,'paper')
            solid=obj.modifiers.new('Page block','SOLIDIFY'); solid.thickness=.009; apply_modifier(obj,solid)
            for line in range(20):
                yy=-.112+line*.011
                for start,end in ((.035,.084),(.095,.168)):
                    pts=[]
                    for k in range(8):
                        xx=start+(end-start)*k/7; u=(xx-.004)/.196
                        pts.append((side*xx,yy,.012+.017*math.sin(PI*u*.9)+.003*(1-u)+.0006))
                    tube('typeset_line',pts,.00020,'ink',resolution=0)
        tube('sewn_gutter',[(0,-.145,.013),(0,0,.014),(0,.145,.013)],.001,'book_sage')
        return
    box('lower_hardcover',(.210,.297,.003),(0,0,.002),'book_sage',.001)
    box('trimmed_page_block',(.200,.286,.023),(.002,0,.015),'paper',.001)
    box('upper_hardcover',(.210,.297,.003),(0,0,.028),'book_sage',.001)
    box('rounded_spine',(.007,.297,.029),(-.102,0,.015),'book_sage',.003)
    for z in (.007,.010,.013,.016,.019,.022,.025):
        tube('individual_leaf_edge',[(.102,-.141,z),(.102,.140,z)],.00010,'paper_edge',resolution=0)
    for y in (-.104,.103):
        box('foil_rule',(.164,.0007,.0002),(.006,y,.0296),'brass',.00005)
    text('original_cover_title','SPACES',.026,(.005,.035,.0297),'brass')
    text('original_cover_subtitle','FORM / LIGHT / LIFE',.007,(.005,-.008,.0297),'paper')
    text('edition','VOLUME 01',.006,(.005,-.080,.0297),'paper')
    box('ribbon_bookmark',(.009,.033,.0007),(.055,-.157,.006),'terracotta',.0002)


def notebook():
    box('cloth_bound_cover_bottom',(.148,.210,.002),(0,0,.0015),'book_charcoal',.001)
    box('rounded_page_block',(.140,.202,.011),(.001,0,.008),'paper',.003)
    box('cloth_bound_cover_top',(.148,.210,.002),(0,0,.0145),'book_charcoal',.001)
    box('rounded_binding',(.007,.210,.015),(-.071,0,.0075),'book_charcoal',.003)
    for z in (.004,.006,.008,.010,.012):
        tube('page_edges',[(.071,-.097,z),(.071,.097,z)],.00009,'paper_edge',resolution=0)
    box('elastic_closure',(.005,.210,.001),(.057,0,.016),'rubber',.0003)
    box('ribbon',(.004,.028,.0005),(-.025,-.112,.003),'terracotta',.0002)
    text('notebook_title','NOTES',.010,(-.006,0,.0158),'brass')


def folder():
    box('bottom_board',(.240,.320,.002),(0,0,.001),'paper_kraft',.001)
    box('paper_bundle',(.221,.303,.018),(.003,-.002,.012),'paper',.001)
    box('folder_front',(.239,.318,.0016),(0,0,.024),'paper_kraft',.0007)
    box('creased_spine',(.004,.320,.024),(-.119,0,.012),'paper_kraft',.001)
    box('index_tab',(.065,.014,.002),(.066,.162,.024),'paper_kraft',.003)
    text('tab_caption','PROJECT',.005,(.066,.162,.0252),'ink')
    box('label',(.125,.045,.0003),(0,.061,.025),'paper',.0001)
    text('folder_label','DESIGN ARCHIVE',.009,(0,.063,.0253),'ink')
    for y in (-.045,-.055,-.065):
        box('printed_label_rule',(.106,.00035,.0001),(0,y,.0251),'ink',.00003)
    for x in (-.090,.090):
        tube('elastic_corner_keeper',[(x-.012,-.145,.0255),(x,-.156,.026),(x+.012,-.145,.0255)],.0009,'book_charcoal')


def stationery():
    # Hexagonal pencil has bare cedar taper, graphite, ferrule and eraser.
    rod('hex_lacquer_pencil',(-.060,-.012,.004),(.055,-.012,.004),.0035,'book_sage',segments=6)
    rod('cedar_sharpening',(.055,-.012,.004),(.070,-.012,.004),.0035,'wood_oak',segments=6,radius_end=.0005)
    rod('graphite_point',(.068,-.012,.004),(.073,-.012,.004),.0007,'ink',segments=12,radius_end=.0001)
    rod('ferrule',(-.068,-.012,.004),(-.059,-.012,.004),.0036,'metal_satin',segments=32)
    for x in (-.066,-.063):
        obj=lathe('ferrule_crimp',[(.0037,0),(.0037,.0004)],'metal_dark',segments=32)
        obj.rotation_euler=(0,PI/2,0); obj.location=(x,-.012,.004)
    rod('eraser',(-.075,-.012,.004),(-.068,-.012,.004),.0035,'terracotta')
    rod('pen_barrel',(-.065,.011,.005),(.045,.011,.005),.0045,'metal_dark')
    rod('pen_nose',(.045,.011,.005),(.061,.011,.005),.0045,'metal_satin',radius_end=.0010)
    rod('ballpoint',(.061,.011,.005),(.064,.011,.005),.0007,'metal_satin')
    rod('click_plunger',(-.073,.011,.005),(-.065,.011,.005),.0027,'metal_satin')
    for x in (.022,.026,.030,.034,.038):
        obj=lathe('grip_machining',[(.0046,0),(.0046,.0004)],'rubber',segments=32)
        obj.rotation_euler=(0,PI/2,0); obj.location=(x,.011,.005)
    tube('spring_clip',[(-.062,.011,.009),(-.057,.011,.0115),(-.034,.011,.0115),(-.030,.011,.010)],.0009,'metal_satin')


def magazine():
    box('magazine_pages',(.207,.294,.004),(0,0,.0025),'paper',.001)
    box('front_cover',(.210,.297,.0006),(0,0,.005),'paper',.0002)
    box('rear_cover',(.210,.297,.0006),(0,0,.0003),'terracotta',.0002)
    box('cover_colour_field',(.182,.171,.00015),(0,-.042,.0054),'book_sage',.0001)
    text('editorial_masthead','HABITAT',.025,(0,.108,.0056),'ink')
    text('editorial_deck','OBJECTS / PEOPLE / PLACES',.006,(0,.082,.0056),'ink')
    # Original abstract architectural cover, not an external photo.
    box('architectural_print_plinth',(.112,.041,.00012),(-.017,-.089,.0056),'paper_kraft',.00004)
    box('architectural_print_column',(.035,.107,.00012),(-.039,-.018,.0056),'paper',.00004)
    obj=lathe('graphic_circle',[(0,0),(.037,0),(.037,.0002),(0,.0002)],'terracotta',(.039,-.021,.0057),segments=64)
    text('cover_issue','09  /  LIVING WELL',.006,(0,-.139,.0056),'ink')
    for y in (-.082,.080):
        tube('saddle_stitch',[(-.105,y-.004,.003),(-.106,y,.003),(-.105,y+.004,.003)],.00025,'metal_satin')


def clothing(hanging=False):
    if not hanging:
        pillow('folded_oxford_body',.280,.340,.047,(0,0,.026),'linen_blue','thread_ivory',power=.30,folds=.0015)
        textile_panel('folded_shirt_upper_panel',.266,.321,.047,'linen_blue',thickness=.0015,amplitude=.0018)
        box('button_placket',(.022,.262,.0018),(0,-.022,.052),'linen_blue',.0007)
        for y in (-.120,-.066,-.012,.042):
            sphere('pearl_button',(.0037,.0037,.001),(0,y,.054),'ceramic_white',24,12)
            for x in (-.0007,.0007):
                sphere('button_hole',(.00035,.0006,.0001),(x,y,.055),'ink',12,6)
        for side in (-1,1):
            vertices=[(0,.099,.054),(side*.053,.143,.071),(side*.062,.104,.056),(side*.032,.063,.054)]
            obj=mesh('folded_collar',vertices,[(0,1,2,3)],'linen_blue')
            sol=obj.modifiers.new('Collar interfacing','SOLIDIFY');sol.thickness=.002;apply_modifier(obj,sol)
            tube('collar_topstitch',vertices[1:],.00045,'thread_ivory')
        tube('neckline',[(-.053,.144,.070),(0,.164,.061),(.053,.144,.070)],.002,'linen_blue')
        return
    # Soft cotton shirt suspended on the separately reusable wooden hanger.
    before=set(bpy.data.objects)
    hanger()
    for obj in set(bpy.data.objects)-before:
        obj.location.z+=.475
    path=[(-.055,.640),(-.130,.640),(-.245,.582),(-.307,.448),(-.225,.402),(-.162,.504),(-.143,.037),(-.090,.019),(0,.023),(.090,.019),(.143,.037),(.162,.504),(.225,.402),(.307,.448),(.245,.582),(.130,.640),(.055,.640),(.044,.600),(0,.578),(-.044,.600)]
    # Tessellate the real garment outline before refining. A radial grid crosses
    # itself at the concave armpits and cannot represent sewn shirt panels.
    planar=bmesh.new()
    boundary=[planar.verts.new((x,0,z)) for x,z in path]
    planar.faces.new(boundary)
    bmesh.ops.triangulate(planar,faces=list(planar.faces))
    bmesh.ops.subdivide_edges(planar,edges=list(planar.edges),cuts=7,use_grid_fill=True)
    planar.verts.ensure_lookup_table();planar.verts.index_update()
    base_coords=[(v.co.x,v.co.z) for v in planar.verts]
    base_faces=[tuple(v.index for v in face.verts) for face in planar.faces]
    boundary_edges=[tuple(v.index for v in edge.verts) for edge in planar.edges if len(edge.link_faces)==1]
    planar.free()
    verts=[];faces=[];n=len(base_coords)
    for side in (-1,1):
        base=len(verts)
        for x,z in base_coords:
            ripple=.006*math.sin(x*63+z*11)+.002*math.cos(z*31-x*19)
            yy=side*(.019+ripple)
            verts.append((x,yy,z))
        for face in base_faces:
            panel_face=tuple(base+i for i in face)
            faces.append(panel_face if side==-1 else tuple(reversed(panel_face)))
    for a,b in boundary_edges:
        faces.append((a,b,b+n,a+n))
    obj=mesh('hanging_cotton_shirt_panels',verts,faces,'linen_blue')
    uv=obj.data.uv_layers.new(name='AuthoredUV')
    for face in obj.data.polygons:
        for li in face.loop_indices:
            point=obj.data.vertices[obj.data.loops[li].vertex_index].co
            uv.data[li].uv=(point.x*5,point.z*5)
    recalc=bmesh.new();recalc.from_mesh(obj.data)
    bmesh.ops.recalc_face_normals(recalc,faces=list(recalc.faces));recalc.to_mesh(obj.data);recalc.free()
    for side in (-1,1):
        for indices,label in ((range(6,11),'hem'),((2,3,4),'sleeve'),((12,13,14),'sleeve'),((16,17,18,19,0),'collar')):
            coords=[]
            for index in indices:
                x,z=path[index];ripple=.006*math.sin(x*63+z*11)+.002*math.cos(z*31-x*19)
                coords.append((x,side*(.019+ripple),z))
            tube('shirt_'+label,coords,.0014,'linen_blue',smooth=False)


def footwear():
    # Anatomical last: a broader forefoot, defined heel and raised laced instep.
    sections=[(-.145,.003,.019,.003),(-.139,.019,.027,.003),(-.126,.037,.037,.003),(-.100,.047,.046,.003),(-.050,.052,.057,.005),(0,.047,.075,.007),(.050,.040,.099,.008),(.094,.036,.109,.006),(.128,.032,.089,.005),(.141,.019,.067,.005),(.145,.003,.045,.005)]
    def shoe_shell(label,key,sole=False):
        vertices=[];faces=[];rings=40
        for y,width,top,bottom in sections:
            for i in range(rings):
                t=2*PI*i/rings
                c,s=math.cos(t),math.sin(t)
                x=math.copysign(abs(c)**.60,c)*width
                if sole:z=.010+math.copysign(abs(s)**.28,s)*.008
                else:z=.012+(top-.012)*(max(0,s)**.85)
                vertices.append((x,y,z))
        for j in range(len(sections)-1):
            for i in range(rings):k=(i+1)%rings;a=j*rings;faces.append((a+i,a+rings+i,a+rings+k,a+k))
        faces.append(tuple(range(rings)));faces.append(tuple((len(sections)-1)*rings+i for i in range(rings-1,-1,-1)))
        return mesh(label,vertices,faces,key)
    shoe_shell('sculpted_rubber_cupsole','rubber_ivory',True)
    shoe_shell('stitched_leather_upper','leather_ivory')
    def upper_at(x,y):
        for first,second in zip(sections,sections[1:]):
            if first[0]<=y<=second[0]:
                u=(y-first[0])/(second[0]-first[0])
                width=first[1]*(1-u)+second[1]*u
                top=first[2]*(1-u)+second[2]*u
                cosine=min(1,abs(x)/width)**(1/.60)
                return .012+(top-.012)*(max(0,1-cosine*cosine)**.425)
        return .095
    for side in (-1,1):
        tube('outsole_stitching',[(side*w*.985,y,.014) for y,w,t,b in sections],.00065,'thread_ivory')
        tube('quarter_panel_seam',[(side*x,y,upper_at(x,y)+.00065) for x,y in ((.040,-.062),(.039,-.005),(.034,.066),(.024,.124))],.00055,'thread_ivory')
    def top_at(y):
        for first,second in zip(sections,sections[1:]):
            if first[0]<=y<=second[0]:
                u=(y-first[0])/(second[0]-first[0]);return first[2]*(1-u)+second[2]*u
        return .095
    verts=[];faces=[]
    for j in range(13):
        y=-.032+j*.131/12
        for i in range(9):
            x=-.021+i*.042/8
            verts.append((x,y,top_at(y)+.003-.003*(x/.021)**2))
    for j in range(12):
        for i in range(8):a=j*9+i;faces.append((a,a+1,a+10,a+9))
    obj=mesh('curved_padded_tongue',verts,faces,'leather_ivory')
    sol=obj.modifiers.new('Tongue leather thickness','SOLIDIFY');sol.thickness=.002;apply_modifier(obj,sol)
    for side in (-1,1):
        tube('tongue_stitch',[(side*.020,y,top_at(y)+.001) for y in (-.03,0,.03,.06,.098)],.0005,'thread_ivory')
    for j in range(6):
        y=-.012+j*.016;z=top_at(y)
        for side in (-1,1):
            eye=lathe('lace_eyelet',[(.002,0),(.003,0),(.003,.001),(.002,.001),(.002,0)],'metal_satin',(side*.025,y,z-.003),segments=20)
        tube('woven_cotton_lace',[(-.025,y,z),(0,y+.007,top_at(y+.007)+.007),(.025,y+.012,top_at(y+.012))],.0013,'thread_ivory')
        tube('woven_cotton_lace',[(.025,y,z),(0,y+.007,top_at(y+.007)+.008),(-.025,y+.012,top_at(y+.012))],.0013,'thread_ivory')
    # Dark interior is surrounded by a rolled ankle collar; it remains visible from above.
    sphere('ankle_opening',(.022,.021,.003),(0,.114,.110),'graphite',32,16)
    tube('rolled_ankle_collar',[(.025*math.cos(i*2*PI/48),.114+.023*math.sin(i*2*PI/48),.111+.001*math.sin(i*2*PI/48)) for i in range(48)],.003,'leather_ivory',True)
    for y in (-.105,-.075,-.045,-.015,.035,.070,.100):
        box('sole_grip_sipe',(.054,.002,.001),(0,y,.002),'rubber_ivory',.0003)
    tube('heel_pull_tab',[(-.010,.137,.078),(-.010,.146,.110),(.010,.146,.110),(.010,.137,.078)],.003,'linen_olive')


def backpack():
    pillow('structured_canvas_body',.300,.165,.375,(0,.004,.210),'canvas_olive','thread_ivory',power=.40,folds=.002)
    # Reorient a second cushion upright for the front pocket.
    before=set(bpy.data.objects)
    pillow('gusseted_front_pocket',.235,.145,.046,(0,0,0),'canvas_olive','thread_ivory',power=.34,folds=.001)
    for obj in set(bpy.data.objects)-before:
        obj.rotation_euler.x=PI/2;obj.location+=(Vector((0,-.083,.125)))
    tube('main_zip_tape',[(-.131,-.008,.209),(-.119,-.025,.349),(0,-.023,.400),(.119,-.025,.349),(.131,-.008,.209)],.004,'fabric_charcoal')
    tube('main_zip_teeth',[(-.131,-.012,.209),(-.119,-.029,.349),(0,-.027,.400),(.119,-.029,.349),(.131,-.012,.209)],.0011,'metal_satin')
    tube('pocket_zip',[(-.090,-.107,.174),(0,-.113,.184),(.090,-.107,.174)],.0017,'metal_satin')
    for x,z,y in ((.070,.187,-.115),(.070,.393,-.030)):
        box('zip_pull',(.009,.002,.025),(x,y,z-.012),'metal_dark',.002)
        box('leather_pull_extension',(.008,.003,.027),(x,y-.003,z-.030),'leather_tan',.002)
    for side in (-1,1):
        tube('padded_shoulder_strap',[(side*.077,.066,.355),(side*.106,.120,.296),(side*.116,.139,.116),(side*.102,.079,.058)],.019,'canvas_olive')
        tube('strap_edge_stitch',[(side*.090,.078,.355),(side*.119,.124,.296),(side*.129,.139,.116)],.0007,'thread_ivory')
        box('strap_adjustment_buckle',(.033,.009,.029),(side*.107,.098,.080),'rubber',.003)
    tube('webbing_carry_handle',[(-.035,.017,.394),(-.031,.019,.435),(0,.019,.446),(.031,.019,.435),(.035,.017,.394)],.007,'canvas_olive')
    box('sewn_leather_badge',(.045,.003,.025),(0,-.109,.123),'leather_tan',.002)
    text('debossed_badge','FIELD',.006,(0,-.111,.123),'ink',rotation=(PI/2,0,0))


def bed_linen(variant='default'):
    width={'single':.920,'king':1.830}.get(variant,1.530)
    depth=2.030
    pillow('fitted_sheet',width,depth,.075,(0,0,.043),'linen_ivory','thread_ivory',power=.20,folds=.004)
    pillow('cotton_duvet',width+.045,depth*.84,.103,(0,-.144,.112),'linen_sand','thread_ivory',power=.24,folds=.010)
    textile_panel('turned_down_duvet_top',width+.045,.330,.166,'linen_ivory',origin=(0,.536),thickness=.007,amplitude=.010,frequency=6)
    for x in (-width*.34,0,width*.34):
        tube('subtle_duvet_baffle',[(x,-.960,.129),(x,-.600,.159),(x,0,.164),(x,.450,.160)],.00065,'thread_ivory')


def blanket(draped=False):
    if draped:
        textile_panel('draped_woven_throw',.800,1.150,.480,'linen_terracotta',drop=.435,amplitude=.013,frequency=7,thickness=.007)
        # The low edge hangs in natural uneven tassels.
        for i in range(48):
            x=-.39+i*.78/47;z=.48-.435+.013*math.sin((x/.8+.5)*2*PI*7+1.8)
            tube('twisted_fringe',[(x,.575,z),(x+.002,.590,z-.016),(x-.001,.596,z-.040)],.0011,'linen_terracotta',resolution=1)
        return
    for j in range(4):
        pillow('folded_throw_layer',.600-j*.003,.400-j*.002,.015,(0,0,.009+j*.015),'linen_terracotta','linen_terracotta',power=.22,folds=.0018)
    for i in range(44):
        x=-.280+i*.56/43
        tube('hand_knotted_fringe',[(x,-.196,.057),(x+.002,-.215,.051),(x-.001,-.233,.047)],.0012,'linen_terracotta',resolution=1)
    for x in (-.25,.25):
        coords=[]
        for j in range(17):
            y=-.18+j*.36/16
            r=((abs(x)/.2955)**(2/.22)+(abs(y)/.197)**(2/.22))**(.22/2)
            z=.054+.015*.49*math.sqrt(max(0,1-r**4))+.015*.015+.00035
            coords.append((x,y,z))
        tube('woven_border',coords,.00055,'linen_ivory',smooth=False)


def towel(rolled=False):
    if rolled:
        # Closed rolled terrycloth cross section with an actual spiral end seam.
        rod('rolled_terry_body',(0,-.140,.062),(0,.140,.062),.061,'towel_ivory',segments=64)
        for y in (-.141,.141):
            pts=[]
            for i in range(160):
                t=i/159*PI*7.2;r=.004+.053*i/159
                pts.append((math.cos(t)*r,y,.062+math.sin(t)*r))
            tube('rolled_spiral_hem',pts,.0012,'thread_ivory',resolution=1)
        tube('outer_towel_hem',[(.057,-.135,.083),(.060,0,.074),(.057,.135,.083)],.0015,'thread_ivory')
        return
    for j in range(3):
        pillow('folded_terry_layer',.300,.200,.022,(0,0,.012+j*.021),'towel_ivory','thread_ivory',power=.27,folds=.001)
    for y in (-.076,-.069,.071,.078):
        coords=[]
        for j in range(25):
            x=-.137+j*.274/24
            r=((abs(x)/.150)**(2/.27)+(abs(y)/.100)**(2/.27))**(.27/2)
            z=.054+.022*.49*math.sqrt(max(0,1-r**4))+.022*.015+.00035
            coords.append((x,y,z))
        tube('woven_dobby_border',coords,.00055,'linen_sand',smooth=False)


def hanger():
    # Laminated curved shoulders, inset trouser rail and nickel hook.
    front=[(-.211,0,.056),(-.194,0,.078),(-.100,0,.103),(-.035,0,.133),(0,0,.144),(.035,0,.133),(.100,0,.103),(.194,0,.078),(.211,0,.056)]
    tube('sculpted_beech_shoulders',front,.010,'wood_oak',resolution=4)
    rod('trouser_rail',(-.194,0,.047),(.194,0,.047),.0055,'wood_oak')
    for x in (-.185,.185):
        rod('rail_screw',(x,-.010,.054),(x,.011,.054),.002,'metal_satin',segments=24)
    tube('swivel_hook',[(0,0,.144),(0,0,.183),(-.013,0,.204),(-.010,0,.225),(.006,0,.235),(.024,0,.227),(.028,0,.208)],.0022,'metal_satin')
    for x in (-.145,.145):
        tube('garment_notch',[(x-.006,-.010,.091),(x,-.011,.086),(x+.006,-.010,.091)],.001,'wood_walnut')


def jewellery():
    # A polished ring with an open setting and clear faceted stone.
    ring=lathe('comfort_fit_ring',[(.009,0),(.011,.0003),(.0115,.001),(.0115,.003),(.011,.0036),(.009,.0038),(.0085,.003),(.0085,.001),(.009,0)],'brass',segments=64)
    ring.rotation_euler.x=PI/2;ring.location=(0,0,.012)
    for side in (-1,1):
        tube('stone_setting_prong',[(side*.004,-.001,.021),(side*.0045,-.001,.028),(side*.003,-.001,.030)],.0007,'brass')
    vertices=[]
    for z,r in ((.024,.001),(.027,.0055),(.029,.004),(.031,.0024)):
        for i in range(8):a=i*PI/4;vertices.append((math.cos(a)*r,math.sin(a)*r-.001,z))
    faces=[]
    for j in range(3):
        for i in range(8):k=(i+1)%8;faces.append((j*8+i,j*8+k,(j+1)*8+k,(j+1)*8+i))
    faces.append(tuple(range(24,32)))
    mesh('brilliant_cut_stone',vertices,faces,'glass_clear',False)
    # A restrained loose chain provides recognisable jewellery context.
    for i in range(60):
        t=i*2*PI/60;center=Vector((.027*math.cos(t),.027*math.sin(t),.0018))
        tangent=Vector((-math.sin(t),math.cos(t),0))
        cross=Vector((0,0,1)) if i%2 else Vector((math.cos(t),math.sin(t),0))
        points=[tuple(center+tangent*.0024*math.cos(a*2*PI/24)+cross*.0013*math.sin(a*2*PI/24)) for a in range(24)]
        tube('interlinked_necklace_chain',points,.00038,'brass',True,resolution=1,smooth=False)
    lathe('pendant',[(0,0),(.005,0),(.005,.001),(0,.001)],'brass',(0,-.031,.001),segments=32)


def soft_toy():
    # Teddy pattern parts with inset suede pads and embroidered facial features.
    sphere('pear_shaped_body',(.079,.060,.090),(0,.022,.121),'teddy_fabric')
    sphere('rounded_head',(.078,.061,.070),(0,-.005,.230),'teddy_fabric')
    for side in (-1,1):
        sphere('ear',(.027,.016,.030),(side*.062,-.002,.280),'teddy_fabric')
        sphere('ear_inset',(.018,.003,.020),(side*.062,-.017,.281),'linen_sand')
        leg=sphere('seated_leg',(.041,.064,.038),(side*.053,-.037,.038),'teddy_fabric');leg.rotation_euler.z=side*.22
        sphere('paw_pad',(.027,.009,.024),(side*.055,-.092,.036),'linen_sand')
        arm=sphere('soft_arm',(.029,.033,.061),(side*.079,.007,.128),'teddy_fabric');arm.rotation_euler.y=side*.44
        sphere('embroidered_eye',(.004,.002,.005),(side*.026,-.060,.241),'ink',24,12)
    sphere('muzzle',(.033,.018,.024),(0,-.060,.218),'linen_sand')
    sphere('embroidered_nose',(.010,.003,.006),(0,-.078,.225),'ink',24,12)
    tube('embroidered_smile',[(-.012,-.077,.214),(0,-.079,.210),(.012,-.077,.214)],.0009,'ink')
    tube('nose_stitch',[(0,-.079,.221),(0,-.079,.210)],.0008,'ink')
    tube('head_centre_seam',[(0,.043,.192),(0,.057,.230),(0,.027,.287),(0,-.036,.287)],.0007,'thread_ivory')
    tube('body_seam',[(0,.079,.067),(0,.083,.128),(0,.064,.193)],.0007,'thread_ivory')
    for side in (-1,1):
        for x in (-.010,0,.010):
            tube('paw_stitch',[(side*.055+x,-.099,.029),(side*.055+x,-.100,.042)],.00055,'thread_ivory')
    tube('soft_neck_ribbon',[(-.051,-.040,.179),(0,-.055,.174),(.051,-.040,.179)],.004,'linen_olive')


def leaf(name, base, tip, width, key='leaf_green', bend=.012):
    a,b=Vector(base),Vector(tip);axis=b-a
    direction=axis.normalized();cross=direction.cross(Vector((0,0,1)))
    if cross.length<.1:cross=direction.cross(Vector((0,1,0)))
    cross.normalize();normal=cross.cross(direction).normalized()
    vertices=[];faces=[];rows=12;cols=6
    for i in range(rows+1):
        u=i/rows;centre=a+axis*u+normal*bend*math.sin(PI*u)
        breadth=width*(math.sin(PI*u)**.75)
        for j in range(cols+1):
            v=j/cols*2-1
            ripple=.0009*math.sin(u*PI*7)*(abs(v)**2)
            pos=centre+cross*breadth*v+normal*(breadth*.20*(1-abs(v))+ripple)
            vertices.append(tuple(pos))
    for i in range(rows):
        for j in range(cols):k=i*(cols+1)+j;faces.append((k,k+1,k+cols+2,k+cols+1))
    obj=mesh(name,vertices,faces,key)
    sol=obj.modifiers.new('Leaf thickness','SOLIDIFY');sol.thickness=.00035;apply_modifier(obj,sol)
    pts=[]
    for i in range(10):u=i/9;pts.append(tuple(a+axis*u+normal*(bend*math.sin(PI*u)+width*.20*math.sin(PI*u)**.75+.0004)))
    if 'leaf' in key:
        tube(name+'_midrib',pts,.00035,'leaf_vein',resolution=1,smooth=False)
    return obj


def plant():
    lathe('stoneware_planter',[(0,0),(.048,0),(.057,.009),(.064,.099),(.063,.105),(.058,.107),(.056,.102),(.051,.017),(0,.017)],'ceramic_sand',segments=72)
    lathe('pot_foot',[(.040,.001),(.049,.001),(.049,.005),(.040,.005),(.040,.001)],'ceramic_sand',segments=64)
    lathe('soil',[(0,.097),(.056,.097),(.057,.100),(0,.100)],'soil',segments=48)
    rng=random.Random(17)
    for i in range(14):
        angle=i*2.399963
        height=.205+.092*((i*7)%13)/12
        radius=.050+.040*(i%4)/3
        base=(.006*math.cos(angle),.006*math.sin(angle),.100)
        branch=(radius*.35*math.cos(angle),radius*.35*math.sin(angle),height-.044)
        tip=(radius*math.cos(angle),radius*math.sin(angle),height)
        tube('peperomia_fleshy_stem',[base,(branch[0]*.25,branch[1]*.25,.154),branch],.0015,'leaf_stem')
        leaf('peperomia_leaf',branch,tip,.025+(.007*(i%3)/2),'leaf_green',bend=.007)
    for i in range(22):
        a=rng.random()*2*PI;r=rng.random()**.5*.050
        sphere('potting_bark',(.003,.002,.0012),(r*math.cos(a),r*math.sin(a),.101),'soil',12,6)


def vase():
    lathe('turned_stoneware_vase',[(0,0),(.041,0),(.046,.004),(.051,.020),(.065,.057),(.070,.093),(.068,.123),(.061,.148),(.050,.172),(.039,.190),(.031,.211),(.030,.244),(.029,.250),(.026,.251),(.024,.247),(.025,.212),(.035,.187),(.047,.166),(.056,.142),(.061,.114),(.062,.085),(.056,.052),(.044,.024),(0,.018)],'ceramic_sand',segments=96)
    lathe('unglazed_foot',[(.033,.001),(.041,.001),(.042,.005),(.034,.005),(.033,.001)],'ceramic_unglazed',segments=64)


def flowers():
    rng=random.Random(19)
    for i in range(7):
        angle=i*2.399963;r=.035+.055*(i%3)/2
        flower=(r*math.cos(angle),r*math.sin(angle),.270+.065*((i*3)%7)/6)
        tube('cut_flower_stem',[(.008*math.cos(angle),.008*math.sin(angle),0),(flower[0]*.3,flower[1]*.3,.160),flower],.0017,'leaf_stem')
        for j in range(2):
            base=(flower[0]*(.36+j*.2),flower[1]*(.36+j*.2),.120+j*.065)
            tip=(base[0]+math.cos(angle+j*2)*.045,base[1]+math.sin(angle+j*2)*.045,base[2]+.036)
            leaf('lanceolate_flower_leaf',base,tip,.013,'leaf_green',.004)
        sphere('flower_receptacle',(.010,.010,.006),(flower[0],flower[1],flower[2]-.008),'leaf_green',24,12)
        # Two irregular rings of cupped petals with separate inner/outer silhouettes.
        for ring in range(2):
            count=8 if ring==0 else 6
            for j in range(count):
                a=j*2*PI/count+ring*.31
                length=.029 if ring==0 else .020
                base=(flower[0]+math.cos(a)*.003,flower[1]+math.sin(a)*.003,flower[2])
                tip=(flower[0]+math.cos(a)*length,flower[1]+math.sin(a)*length,flower[2]+.008+ring*.005)
                leaf('cupped_flower_petal',base,tip,.010 if ring==0 else .008,'petal_ivory',bend=-.004)
        for j in range(12):
            a=j*2.399963;r=.007*math.sqrt((j+.5)/12)
            sphere('flower_stamen',(.0017,.0017,.002),(flower[0]+r*math.cos(a),flower[1]+r*math.sin(a),flower[2]+.005),'pollen',12,6)


def artwork():
    # Back lies in Y=0; all front details project toward Blender -Y.
    box('frame_backing',(.395,.007,.495),(0,-.006,.250),'paper_kraft',.001)
    for x in (-.191,.191):
        box('oak_frame_stile',(.018,.027,.500),(x,-.0135,.250),'wood_oak',.001)
    for z in (.009,.491):
        box('oak_frame_rail',(.368,.027,.018),(0,-.0135,z),'wood_oak',.001)
    box('gallery_mount',(.363,.002,.463),(0,-.014,.250),'paper',.0005)
    box('art_paper',(.287,.0005,.381),(0,-.0156,.250),'paper_kraft',.0002)
    # Original minimal composition on warm stock.
    box('ochre_composition',(.085,.0002,.202),(-.060,-.016,.224),'terracotta',.00005)
    disc=lathe('sage_disc',[(0,0),(.072,0),(.072,.0002),(0,.0002)],'book_sage',segments=96)
    disc.rotation_euler=(PI/2,0,0);disc.location=(.021,-.016,.342)
    box('charcoal_horizon',(.180,.0002,.003),(0,-.0162,.158),'ink',.00005)
    text('edition_number','STUDY 01',.006,(.092,-.0163,.075),'ink',(PI/2,0,0))
    mesh('thin_clear_glazing',[(-.1835,-.018,.0165),(.1835,-.018,.0165),(.1835,-.018,.4835),(-.1835,-.018,.4835)],[(0,1,2,3)],'glass_clear',False)
    for x in (-.140,.140):
        box('back_retainers',(.026,.002,.009),(x,-.001,.465),'metal_dark',.001)
    tube('picture_wire',[(-.137,-.001,.425),(0,.004,.462),(.137,-.001,.425)],.0008,'metal_satin')


def mug(takeaway=False):
    if takeaway:
        lathe('paper_cup',[(0,0),(.027,0),(.030,.006),(.043,.111),(.042,.116),(.039,.117),(.037,.112),(.025,.006),(0,.006)],'paper',segments=72)
        lathe('corrugated_sleeve',[(.033,.034),(.037,.074),(.038,.076),(.035,.078),(.031,.035),(.033,.034)],'paper_kraft',segments=72)
        lathe('sip_lid',[(0,.116),(.045,.116),(.046,.120),(.044,.125),(.039,.127),(.037,.138),(.032,.140),(0,.140)],'rubber_ivory',segments=72)
        box('drinking_slot',(.014,.003,.0005),(0,-.027,.141),'ink',.001)
        for a in range(48):
            t=a*2*PI/48
            tube('sleeve_vertical_flute',[(.033*math.cos(t),.033*math.sin(t),.038),(.0365*math.cos(t),.0365*math.sin(t),.073)],.00028,'paper_kraft',resolution=0)
        return
    lathe('glazed_mug_body',[(0,0),(.027,0),(.034,.003),(.039,.012),(.040,.079),(.041,.094),(.040,.099),(.037,.100),(.035,.097),(.035,.022),(.032,.013),(0,.012)],'ceramic_white',segments=80)
    lathe('unglazed_foot_ring',[(.024,.001),(.029,.001),(.030,.003),(.027,.004),(.024,.004),(.024,.001)],'ceramic_unglazed',segments=64)
    tube('cast_ceramic_handle',[(.036,0,.082),(.060,0,.085),(.075,0,.063),(.068,0,.035),(.038,0,.024)],.007,'ceramic_white',resolution=5)


def glass():
    profile=[(0,0),(.027,0),(.032,.004),(.034,.012),(.0375,.135),(.037,.140),(.0354,.1405),(.034,.137),(.030,.018),(0,.012)]
    lathe('hand_blown_tumbler',profile,'glass_clear',segments=96)
    lathe('thick_glass_base',[(0,.003),(.030,.003),(.031,.008),(.029,.012),(0,.012)],'glass_clear',segments=80)


def bottle():
    lathe('reusable_bottle',[(0,0),(.027,0),(.034,.005),(.035,.016),(.035,.180),(.032,.190),(.023,.200),(.019,.208),(.019,.231),(.017,.233),(.015,.231),(.015,.207),(.019,.198),(.028,.185),(.030,.175),(.030,.012),(0,.009)],'glass_amber',segments=80)
    lathe('threaded_aluminium_cap',[(0,.232),(.021,.232),(.022,.234),(.022,.245),(.020,.248),(0,.248)],'metal_dark',segments=80)
    for i in range(48):
        t=i*2*PI/48
        tube('cap_grip_knurl',[(.022*math.cos(t),.022*math.sin(t),.235),(.022*math.cos(t),.022*math.sin(t),.244)],.00035,'metal_satin',resolution=0)
    # Curved label conforms to the glass cylinder.
    vertices=[];faces=[]
    for z in (.073,.145):
        for i in range(33):
            t=-PI*.78+i*PI*1.56/32
            vertices.append((.0353*math.sin(t),-.0353*math.cos(t),z))
    for i in range(32):faces.append((i,i+1,i+34,i+33))
    mesh('bottle_paper_label',vertices,faces,'paper')
    text('bottle_original_label','STILL',.009,(0,-.0357,.114),'ink',(PI/2,0,0))
    text('bottle_volume','500 ml',.004,(0,-.0357,.094),'ink',(PI/2,0,0))


def jar():
    lathe('ceramic_canister',[(0,0),(.042,0),(.048,.004),(.050,.012),(.050,.140),(.048,.146),(.044,.146),(.044,.020),(.040,.014),(0,.014)],'ceramic_sand',segments=80)
    lathe('silicone_lid_gasket',[(.043,.143),(.048,.143),(.048,.147),(.043,.147),(.043,.143)],'rubber',segments=64)
    lathe('turned_oak_lid',[(0,.147),(.052,.147),(.054,.150),(.054,.158),(.051,.162),(0,.162)],'wood_oak',segments=80)
    text('canister_label','PANTRY',.008,(0,-.0503,.082),'ink',(PI/2,0,0))
    text('canister_subtitle','DRY GOODS',.004,(0,-.0503,.069),'ink',(PI/2,0,0))


def crockery(bowl=False):
    if bowl:
        profile=[(0,0),(.046,0),(.052,.004),(.056,.010),(.066,.024),(.084,.053),(.095,.077),(.094,.081),(.090,.082),(.086,.077),(.075,.049),(.057,.023),(.043,.014),(0,.014)]
        lathe('stoneware_bowl',profile,'ceramic_white',segments=96)
        lathe('bowl_foot',[(.034,.001),(.045,.001),(.046,.005),(.034,.005),(.034,.001)],'ceramic_unglazed',segments=64)
        return
    profile=[(0,.004),(.077,.004),(.082,.002),(.088,.002),(.090,.006),(.115,.010),(.128,.018),(.131,.022),(.131,.025),(.128,.027),(.119,.026),(.096,.019),(.084,.014),(0,.014)]
    lathe('dinner_plate',profile,'ceramic_white',segments=96)
    lathe('plate_foot_ring',[(.078,0),(.087,0),(.088,.003),(.078,.003),(.078,0)],'ceramic_unglazed',segments=64)


def cutlery():
    # Fully modelled forged handles with flared transitions and four fork tines.
    def handle(label,x):
        profile=[(-.106,.004),(-.103,.006),(-.083,.0065),(-.030,.0042),(.009,.0030),(.040,.004)]
        verts=[];faces=[];n=16
        for y,w in profile:
            for i in range(n):a=2*PI*i/n;verts.append((x+w*math.cos(a),y,.003+.0018*math.sin(a)))
        for j in range(len(profile)-1):
            for i in range(n):k=(i+1)%n;a=j*n;faces.append((a+i,a+n+i,a+n+k,a+k))
        faces.append(tuple(range(n)));faces.append(tuple((len(profile)-1)*n+i for i in range(n-1,-1,-1)))
        mesh(label+'_forged_handle',verts,faces,'metal_satin')
    handle('fork',-.037)
    box('fork_shoulder',(.022,.029,.0025),(-.037,.050,.005),'metal_satin',.001)
    for dx in (-.0084,-.0028,.0028,.0084):
        tube('fork_tine',[(-.037+dx,.055,.006),(-.037+dx,.078,.009),(-.037+dx,.102,.011)],.0017,'metal_satin',resolution=3)
    handle('spoon',.003)
    tube('spoon_forged_neck',[(.003,.025,.003),(.003,.042,.004),(.003,.058,.008)],.0032,'metal_satin',resolution=3)
    # Ellipsoidal shallow bowl with a real concave interior and outer surface.
    vertices=[];faces=[];rows=10;steps=48
    for layer in (0,1):
        for j in range(rows+1):
            r=j/rows
            for i in range(steps):
                a=2*PI*i/steps
                vertices.append((.003+.019*r*math.cos(a),.078+.032*r*math.sin(a),.004+.011*r*r-layer*.0015))
        offset=layer*(rows+1)*steps
        for j in range(rows):
            for i in range(steps):
                k=(i+1)%steps;a=offset+j*steps
                faces.append((a+i,a+steps+i,a+steps+k,a+k) if layer==0 else (a+i,a+k,a+steps+k,a+steps+i))
    edge=(rows+1)*steps
    for i in range(steps):k=(i+1)%steps;faces.append((rows*steps+i,rows*steps+k,edge+rows*steps+k,edge+rows*steps+i))
    mesh('spoon_concave_bowl',vertices,faces,'metal_satin')
    handle('knife',.043)
    coords=[(.037,.023,.003),(.039,.108,.003),(.047,.113,.003),(.053,.104,.003),(.053,.033,.003),(.048,.023,.003)]
    obj=mesh('knife_blade',coords,[tuple(range(6))],'metal_satin',False)
    sol=obj.modifiers.new('Blade gauge','SOLIDIFY');sol.thickness=.0018;apply_modifier(obj,sol);bevel(obj,.0006,3)
    for j in range(18):
        tube('knife_serration',[(.0527,.049+j*.003,.0038),(.0516,.050+j*.003,.0038)],.00018,'metal_dark',resolution=0)


def fruit():
    # Five-lobed apple with recessed stem and calyx; silhouette is not spherical.
    vertices=[];faces=[];segments=64;rings=32
    for j in range(rings+1):
        theta=PI*j/rings
        for i in range(segments):
            phi=2*PI*i/segments
            radius=.041*math.sin(theta)*(1+.034*math.cos(phi*5)*(abs(math.cos(theta))**3))
            z=.040+.038*math.cos(theta)-.006*math.exp(-(theta/.25)**2)+.003*math.exp(-((PI-theta)/.30)**2)
            radius*=1+.06*math.cos(theta)
            vertices.append((radius*math.cos(phi),radius*math.sin(phi),z))
    for j in range(rings):
        for i in range(segments):k=(i+1)%segments;a=j*segments;faces.append((a+i,a+segments+i,a+segments+k,a+k))
    apple=mesh('apple_flesh_and_skin',vertices,faces,'apple_red')
    spherical_uv(apple,segments,rings,1.3,.65)
    tube('woody_stem',[(0,0,.072),(.002,.001,.081),(.001,.002,.089)],.0016,'wood_walnut')
    leaf('apple_leaf',(.001,.001,.081),(.030,.006,.087),.007,'leaf_green',.003)
    for i in range(5):
        a=i*2*PI/5
        tube('calyx',[(0,0,.005),(.003*math.cos(a),.003*math.sin(a),.004)],.0008,'wood_walnut',resolution=1)


def bread():
    # Naturally irregular sourdough demi-loaf with three expanded scoring cuts.
    vertices=[];faces=[];segments=128;rings=64
    for j in range(rings+1):
        theta=PI*j/rings
        for i in range(segments):
            phi=2*PI*i/segments
            ripple=1+.017*math.sin(phi*7+theta*9)+.012*math.sin(phi*13-theta*5)
            x=.074*math.sin(theta)*math.cos(phi)*ripple
            y=.044*math.sin(theta)*math.sin(phi)*ripple
            z=max(.003,.031+.032*math.cos(theta)*ripple)
            if z>.038 and abs(y)<.030:
                distance=min(abs(x-score-y*.25) for score in (-.032,0,.032))
                z-=.0038*math.exp(-(distance/.0035)**2)*max(0,1-(abs(y)/.030)**6)
            vertices.append((x,y,z))
    for j in range(rings):
        for i in range(segments):k=(i+1)%segments;a=j*segments;faces.append((a+i,a+segments+i,a+segments+k,a+k))
    loaf=mesh('baked_sourdough_crust',vertices,faces,'bread_crust')
    spherical_uv(loaf,segments,rings,1.7,.70)
    # Scoring is sculpted into the closed loaf above. A face-index material mask
    # made the cut edges visibly saw-toothed at close viewing, and separate lip
    # tubes resembled added trim, so the baked surface remains continuous.


def food_packet(variant='default'):
    if variant=='snack':width,depth,height=.145,.048,.200;key='book_sage';title='PANTRY';subtitle='ROASTED NUTS'
    elif variant=='ingredient':width,depth,height=.165,.074,.260;key='paper';title='MILL';subtitle='PLAIN FLOUR'
    else:width,depth,height=.160,.070,.230;key='paper_kraft';title='DAILY';subtitle='ROASTED COFFEE'
    vertices=[];faces=[];n=48;levels=28
    for j in range(levels+1):
        u=j/levels;z=.003+u*(height-.012)
        taper=1-.10*abs(u-.5)*2
        pinch=1-.65*max(0,(u-.83)/.17)
        for i in range(n):
            a=i*2*PI/n;c,s=math.cos(a),math.sin(a)
            x=math.copysign(abs(c)**.34,c)*width*.5*taper
            y=math.copysign(abs(s)**.50,s)*depth*.5*pinch
            y+=.0018*math.sin(x*86+u*13)*(max(0,u-.65)+max(0,.22-u))*3
            x+=.001*math.sin(u*36+a*9)
            vertices.append((x,y,z))
    for j in range(levels):
        for i in range(n):k=(i+1)%n;a=j*n;faces.append((a+i,a+k,a+n+k,a+n+i))
    faces.append(tuple(range(n-1,-1,-1)));faces.append(tuple(levels*n+i for i in range(n)))
    mesh('gusseted_packaging',vertices,faces,key)
    box('heat_sealed_top',(width*.90,.010,.011),(0,0,height-.004),key,.001)
    tube('folded_side_seam',[(width*.44,0,.008),(width*.49,0,height*.50),(width*.44,0,height-.01)],.001,key)
    box('front_label',(width*.69,.0006,height*.40),(0,-depth*.504,height*.51),'paper',.0002)
    text('original_package_brand',title,width*.135,(0,-depth*.510,height*.59),'ink',(PI/2,0,0))
    text('original_package_contents',subtitle,width*.034,(0,-depth*.512,height*.48),'ink',(PI/2,0,0))
    text('net_weight','250 g' if variant=='default' else 'PANTRY ESSENTIALS',width*.026,(0,-depth*.512,height*.37),'ink',(PI/2,0,0))
    if variant=='default':
        disc=lathe('one_way_valve',[(0,0),(.007,0),(.007,.001),(0,.001)],'metal_dark',segments=32)
        disc.rotation_euler.x=PI/2;disc.location=(0,-depth*.48,height*.81)
        for dx in (-.002,0,.002):sphere('valve_hole',(.0005,.0003,.0005),(dx,-depth*.50,height*.81),'ink',12,6)
    for side in (-1,1):
        tube('gusset_fold',[(side*width*.43,-depth*.34,.010),(side*width*.49,0,height*.38),(side*width*.43,-depth*.15,height*.91)],.0005,key)


def dispenser():
    lathe('glazed_dispenser_body',[(0,0),(.026,0),(.034,.004),(.040,.020),(.040,.105),(.037,.119),(.026,.129),(.017,.132),(.017,.146),(0,.146)],'ceramic_sand',segments=80)
    lathe('pump_collar',[(0,.135),(.023,.135),(.024,.138),(.024,.149),(.021,.152),(0,.152)],'metal_satin',segments=64)
    rod('pump_stem',(0,0,.150),(0,0,.172),.007,'metal_satin')
    lathe('pump_head',[(0,.168),(.015,.168),(.017,.171),(.017,.179),(.013,.183),(0,.183)],'metal_satin',segments=64)
    tube('bent_spout',[(0,0,.177),(0,-.032,.177),(0,-.041,.172)],.004,'metal_satin',resolution=4)
    rod('spout_outlet',(0,-.041,.171),(0,-.041,.168),.0025,'ink')
    text('dispenser_label','HAND',.008,(0,-.0403,.080),'ink',(PI/2,0,0))
    text('dispenser_subtitle','WASH',.006,(0,-.0403,.066),'ink',(PI/2,0,0))


def tissues():
    # A fitted sleeve with recessed top opening and a three-dimensional tissue.
    box('cardboard_box',(.230,.120,.091),(0,0,.0455),'paper_kraft',.005)
    box('linen_cover_top',(.232,.122,.006),(0,0,.092),'linen_sand',.002)
    slot=lathe('aperture_rim',[(.021,0),(.025,0),(.026,.001),(.024,.002),(.021,.002),(.021,0)],'linen_sand',segments=64)
    slot.scale.x=2.4;slot.scale.y=.6;slot.location=(0,0,.095)
    hole=sphere('recessed_tissue_opening',(.052,.012,.001),(0,0,.096),'ink')
    vertices=[];faces=[];nx,ny=28,22
    for j in range(ny+1):
        v=j/ny
        for i in range(nx+1):
            u=i/nx;x=(u-.5)*(.055+.020*v)
            y=(v-.5)*.041
            z=.097+.063*math.sin(PI*v*.75)+.014*math.sin(u*PI*5)*math.sin(PI*v)
            x+=.010*math.sin(v*3)
            vertices.append((x,y,z))
    for j in range(ny):
        for i in range(nx):a=j*(nx+1)+i;faces.append((a,a+1,a+nx+2,a+nx+1))
    obj=mesh('pulled_soft_tissue',vertices,faces,'paper_tissue')
    sol=obj.modifiers.new('Tissue gauge','SOLIDIFY');sol.thickness=.0003;apply_modifier(obj,sol)
    for y in (-.060,.060):
        tube('cover_edge_stitch',[(-.109,y,.089),(0,y,.091),(.109,y,.089)],.00055,'thread_ivory')
    box('bottom_fold',(.218,.104,.001),(0,0,.001),'paper_kraft',.0003)


def clock():
    # Analogue oak desk clock: recessed dial, glass lens, numerals and rear battery hatch.
    body=lathe('turned_clock_housing',[(0,0),(.060,0),(.065,.005),(.065,.044),(.061,.050),(.056,.050),(.055,.041),(0,.041)],'wood_oak',segments=96)
    body.rotation_euler.x=PI/2;body.location=(0,.025,.066)
    face=lathe('porcelain_dial',[(0,0),(.055,0),(.055,.002),(0,.002)],'ceramic_white',segments=96)
    face.rotation_euler.x=PI/2;face.location=(0,-.018,.066)
    for i in range(60):
        t=i*2*PI/60;r=.048
        length=.006 if i%5==0 else .0025
        a=(math.sin(t)*(r-length),-.021,.066+math.cos(t)*(r-length))
        b=(math.sin(t)*r,-.021,.066+math.cos(t)*r)
        rod('minute_marker',a,b,.00055 if i%5==0 else .00025,'ink',segments=12)
    for numeral in (12,3,6,9):
        angle=numeral*PI/6
        text('dial_numeral',str(numeral),.007,(math.sin(angle)*.038,-.022,.066+math.cos(angle)*.038),'ink',(PI/2,0,0))
    rod('hour_hand',(0,-.024,.066),(-.015,-.024,.087),.0011,'metal_dark',segments=16)
    rod('minute_hand',(0,-.025,.066),(.030,-.025,.086),.00075,'metal_dark',segments=16)
    rod('seconds_hand',(.007,-.026,.076),(-.020,-.026,.037),.00030,'terracotta',segments=12)
    sphere('central_hand_pin',(.0025,.0015,.0025),(0,-.026,.066),'brass',24,12)
    lens=lathe('clock_glass_lens',[(0,0),(.056,0),(.056,.001),(0,.001)],'glass_clear',segments=96)
    lens.rotation_euler.x=PI/2;lens.location=(0,-.029,.066)
    box('rear_battery_cover',(.043,.002,.052),(0,.026,.064),'metal_dark',.003)
    box('rear_cover_latch',(.012,.003,.004),(0,.028,.042),'rubber',.001)
    for x in (-.029,.029):
        sphere('desk_rubber_foot',(.009,.022,.003),(x,0,.003),'rubber',24,12)


def mattress(variant='default'):
    size = MATTRESS_SIZE_BY_ID[variant]
    width, depth = size['WidthMm'] / 1000, size['LengthMm'] / 1000
    # Dimensions describe the complete footprint, including sewn welts and
    # handles. The recessed sidewall leaves room for flat lifting webbing under
    # the quilt edge, rather than thick rope handles protruding beyond the bed.
    box('spring_core_sidewall',(width-.012,depth-.012,.214),(0,0,.120),'mattress_side',.050)
    top_welt_radius = min(.002,.044*.025)
    pillow('quilted_top_panel',width-2*top_welt_radius,depth-2*top_welt_radius,.044,(0,0,.236),'mattress_ivory','thread_ivory',power=.17,folds=.0015)
    pillow('lower_padded_panel',width-.014,depth-.014,.025,(0,0,.015),'mattress_ivory','thread_ivory',power=.17,folds=.0008)
    for z in (.033,.219):
        tube('corded_edge_piping',[(x,y,z) for x,y in roundrect(width-.0064,depth-.0064,.050,12)],.0032,'thread_ivory',True,resolution=2)
    # Diamond quilting follows the crown surface, with small real tuft dimples.
    spacing=.165
    for orientation in (-1,1):
        for index in range(-14,15):
            points=[]
            intercept=index*spacing
            for j in range(45):
                y=-depth*.45+j*depth*.90/44;x=intercept+orientation*y*.65
                if abs(x)<=width*.45:
                    crown=.254-.011*(abs(x)/(width*.5))**5-.011*(abs(y)/(depth*.5))**5
                    points.append((x,y,crown))
            if len(points)>1:tube('diamond_quilt_stitch',points,.00055,'thread_ivory',resolution=0)
    for side in (-1,1):
        for y in (-.48,.48):
            # A 20mm-wide, 1mm-thick textile strap bows 4mm away from the
            # recessed sidewall. Its entire outer surface stays inside the
            # nominal width, as do the stitched reinforcement patches.
            vertices, faces = [], []
            segments = 16
            for i in range(segments+1):
                t = i/segments
                x = side*(width*.5-.0065+.004*math.sin(PI*t))
                yy = y-.080+.160*t
                z = .136-.006*math.sin(PI*t)
                for dx,dz in ((-.0005,-.010),(.0005,-.010),(.0005,.010),(-.0005,.010)):
                    vertices.append((x+dx,yy,z+dz))
            for i in range(segments):
                for j in range(4):
                    k=(j+1)%4
                    faces.append((i*4+j,(i+1)*4+j,(i+1)*4+k,i*4+k))
            faces.extend(((3,2,1,0),(segments*4,segments*4+1,segments*4+2,segments*4+3)))
            mesh('woven_turning_handle',vertices,faces,'mattress_side')
            for yy in (y-.080,y+.080):
                box('handle_reinforcement',(.002,.025,.039),(side*(width*.5-.0055),yy,.135),'linen_ivory',.001)
    box('manufacturer_label',(.120,.001,.046),(width*.27,-depth*.5+.0055,.113),'paper',.0005)
    text('original_mattress_mark','NEOSPACE',.009,(width*.27,-depth*.5+.0048,.118),'ink',(PI/2,0,0))
    text('mattress_size',size['Name'].upper(),.005,(width*.27,-depth*.5+.0048,.101),'ink',(PI/2,0,0))


def build(number, variant='default'):
    """Build a numbered family or explicitly named geometry variant."""
    recipes={
        1:lambda:book(variant=='open'),2:notebook,3:folder,4:stationery,5:magazine,
        6:lambda:clothing(variant=='hanging'),7:footwear,8:backpack,
        9:lambda:pillow('sleeping_pillow',.700,.450,.170,(0,0,.087),'linen_ivory','thread_ivory',folds=.003),
        10:lambda:bed_linen(variant),
        11:lambda:pillow('scatter_cushion',.450,.450,.154,(0,0,.079),'linen_olive','thread_ivory',folds=.002),
        12:lambda:blanket(variant=='draped'),13:lambda:towel(variant=='rolled'),14:hanger,15:jewellery,16:soft_toy,
        17:plant,18:vase,19:flowers,20:artwork,21:lambda:mug(variant=='takeaway'),22:glass,23:bottle,24:jar,
        25:lambda:crockery(variant=='bowl'),26:cutlery,27:fruit,28:bread,29:lambda:food_packet(variant),
        30:dispenser,31:tissues,32:clock,87:lambda:mattress(variant),
    }
    if number not in recipes:
        raise ValueError('Household modeller does not own inventory item '+str(number))
    recipes[number]()
