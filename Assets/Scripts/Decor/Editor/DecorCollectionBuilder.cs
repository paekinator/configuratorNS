#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

/// <summary>Reproducible import of original Blender exports, URP surfaces, prefabs and real model previews.</summary>
public static class DecorCollectionBuilder
{
    const string Root = "Assets/Decor";
    const string ResourcesRoot = "Assets/Resources/Decor";
    const string Evidence = "projects/configurator/validation/decor-collection";
    [Serializable] sealed class MaterialFile { public MaterialSpec[] materialList; }
    [Serializable] sealed class MaterialSpec
    { public string name; public float[] color; public float metallic, roughness, alpha; public bool doubleSided; }
    [Serializable] sealed class ModelReport
    { public int number; public string id, name, variant, model, source; public float[] sizeMm; public int[] triangles; public string[] materials; }
    [Serializable] sealed class Catalogue
    { public int Version; public string SourceDocument, DimensionNotes; public DecorAssetDefinition[] Entries; }
    [Serializable] sealed class MattressSizes { public MattressSize[] Sizes; }
    [Serializable] sealed class MattressSize { public string Id, Name; public float WidthMm, LengthMm; }
    [Serializable] sealed class ItemProof
    { public int number; public string id, name, prefab; public Vector3 measuredMm; public string[] variants; public int lod0Triangles, materialSlots; }
    [Serializable] sealed class Proof
    { public string lighting = "StageLighting.ApplySun / ApplyAmbient, active project URP pipeline"; public List<ItemProof> items = new List<ItemProof>(); }
    static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();

    [MenuItem("NEOSPACE/Decor/Build original collection")]
    public static void Build()
    {
        Directory.CreateDirectory(Root + "/Materials");
        Directory.CreateDirectory(ResourcesRoot + "/Prefabs");
        Directory.CreateDirectory(ResourcesRoot + "/Thumbnails");
        Directory.CreateDirectory(Evidence + "/views");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        BuildMaterials();
        var reports = Directory.GetFiles("Tools/DecorSource/BuildReports", "*.json")
            .Select(path => JsonUtility.FromJson<ModelReport>(File.ReadAllText(path))).ToArray();
        var catalogue = JsonUtility.FromJson<Catalogue>(File.ReadAllText(ResourcesRoot + "/decor-catalogue.json"));
        var proof = File.Exists(Evidence+"/collection-proof.json") ? JsonUtility.FromJson<Proof>(File.ReadAllText(Evidence+"/collection-proof.json")) : new Proof();
        string[] arguments=Environment.GetCommandLineArgs();
        int filterIndex=Array.IndexOf(arguments,"-decorNumbers");
        HashSet<int> filter=filterIndex>=0 && filterIndex+1<arguments.Length
            ? new HashSet<int>(arguments[filterIndex+1].Split(',').Select(int.Parse)) : null;
        var lightingScene=EditorSceneManager.OpenScene("Assets/Scenes/ConfiguratorScene.unity",OpenSceneMode.Single);
        var sourceSun=Object.FindObjectsByType<Light>(FindObjectsSortMode.None).FirstOrDefault(light=>light.type==LightType.Directional);
        foreach(var existing in lightingScene.GetRootGameObjects()) existing.SetActive(false);
        var sun = new GameObject("NEOSPACE studio sun").AddComponent<Light>();
        if(sourceSun) EditorUtility.CopySerialized(sourceSun,sun);
        sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(StageLighting.SunAngles);
        StageLighting.ApplySun(sun); StageLighting.ApplyAmbient();
        var cam = new GameObject("Collection camera").AddComponent<Camera>();
        cam.enabled = false; cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.83f,.82f,.78f); cam.nearClipPlane = .0001f; cam.farClipPlane = 100;
        cam.orthographic = true; cam.allowHDR = true; cam.allowMSAA = true;
        cam.gameObject.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); floor.name = "Preview ground";
        var groundMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        groundMat.SetColor("_BaseColor", new Color(.76f,.75f,.71f)); groundMat.SetFloat("_Smoothness",.18f);
        floor.GetComponent<Renderer>().sharedMaterial = groundMat;
        floor.transform.localScale = Vector3.one * 10;
        foreach (var entry in catalogue.Entries)
        {
            if(filter!=null && !filter.Contains(entry.ChecklistNumber)) continue;
            var family = reports.Where(r => r.number == entry.ChecklistNumber).OrderBy(r => r.variant == "default" ? 0 : 1).ThenBy(r=>r.variant).ToArray();
            if (family.Length == 0 || family[0].variant != "default") continue;
            string slug = entry.Id.Substring("neospace.decor.".Length);
            var prefabRoot = new GameObject(slug);
            var models = new GameObject("Models"); models.transform.SetParent(prefabRoot.transform,false);
            var variants = new List<DecorMaterialVariant>();
            int triangles = 0, slots = 0;
            Vector3 defaultMm = Vector3.zero;
            foreach (var report in family)
            {
                ImportModel(report.model);
                var imported = AssetDatabase.LoadAssetAtPath<GameObject>(report.model);
                if (!imported) throw new InvalidOperationException("Missing imported model " + report.model);
                var group = new GameObject(report.variant); group.transform.SetParent(models.transform,false);
                var art = Object.Instantiate(imported,group.transform,false); art.name="Geometry";
                // FBX's handedness conversion preserves +Y up but reverses the
                // authored -Y viewing direction. Present all assets toward +Z.
                art.transform.localRotation=Quaternion.Euler(0,180,0)*art.transform.localRotation;
                foreach (var old in art.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
                var renderers = art.GetComponentsInChildren<MeshRenderer>(true);
                foreach (var renderer in renderers)
                {
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                    renderer.receiveShadows = true;
                    var materials = renderer.sharedMaterials;
                    for (int i=0;i<materials.Length;i++)
                    {
                        string key=materials[i] ? materials[i].name.Replace(" (Instance)","") : "";
                        if (!Materials.TryGetValue(key,out var material)) throw new InvalidOperationException("Unresolved PBR material: " + key + " in " + report.model);
                        materials[i]=material;
                    }
                    renderer.sharedMaterials=materials;
                }
                var lods=new List<LOD>();
                for (int level=0;level<3;level++)
                {
                    var subset=renderers.Where(r=>r.name.EndsWith("LOD"+level,StringComparison.Ordinal)).Cast<Renderer>().ToArray();
                    if(subset.Length!=1) throw new InvalidOperationException("Expected one consolidated LOD"+level+" in "+report.model);
                    lods.Add(new LOD(level==0?.4f:level==1?.13f:.01f,subset));
                }
                Bounds local=LocalBounds(group.transform,lods[0].renderers);
                // Bake exporter orientation into the visual hierarchy; the passive
                // prefab has an identity root and a bottom-centre support pivot.
                art.transform.localPosition-=new Vector3(local.center.x,local.min.y,local.center.z);
                local=LocalBounds(group.transform,lods[0].renderers);
                var collider=group.AddComponent<BoxCollider>(); collider.center=local.center; collider.size=local.size;
                var lodGroup=group.AddComponent<LODGroup>(); lodGroup.SetLODs(lods.ToArray()); lodGroup.RecalculateBounds();
                if(report.variant=="default")
                {
                    defaultMm=local.size*1000f;
                    triangles=report.triangles[0]; slots=lods[0].renderers[0].sharedMaterials.Length;
                }
                else variants.Add(new DecorMaterialVariant { Id=report.variant, Name=ObjectNames.NicifyVariableName(report.variant.Replace('-',' ')),ModelRoot="Models/"+report.variant, SizeMm=local.size*1000f });
                group.SetActive(report.variant=="default");
            }
            entry.SizeMm=defaultMm; entry.PrefabUnitsPerMetre=1;
            entry.DefaultModelRoot="Models/default"; entry.Variants=variants.ToArray();
            entry.DefaultVariantName=DefaultVariantName(entry.ChecklistNumber);
            if(entry.ChecklistNumber==87)
            {
                var sizes=JsonUtility.FromJson<MattressSizes>(File.ReadAllText("Tools/DecorSource/mattress-sizes.json")).Sizes;
                if(sizes==null || sizes.Length==0 || sizes.Select(s=>s.Id).Distinct().Count()!=sizes.Length ||
                    sizes.Count(s=>s.Id=="default")!=1 || sizes.Length!=variants.Count+1)
                    throw new InvalidOperationException("Mattress size definitions must map one-to-one to the supplied model forms.");
                foreach(var size in sizes)
                {
                    DecorMaterialVariant choice=size.Id=="default"?null:variants.Find(v=>v.Id==size.Id);
                    if(size.Id!="default" && choice==null) throw new InvalidOperationException("Missing mattress size model: "+size.Id);
                    Vector3 measured=choice!=null?choice.SizeMm:defaultMm;
                    if(Mathf.Abs(measured.x-size.WidthMm)>1f || Mathf.Abs(measured.z-size.LengthMm)>1f)
                        throw new InvalidOperationException("Mattress footprint does not match its size definition: "+size.Id+" "+measured);
                    if(choice!=null) choice.Name=size.Name; else entry.DefaultVariantName=size.Name;
                }
                variants=variants.OrderBy(v=>Array.FindIndex(sizes,s=>s.Id==v.Id)).ToList();
                entry.Variants=variants.ToArray();
                entry.ShowDimensions=true;
                entry.Keywords=new[]{"bedding","bed","sleep","single","long single","king single","double","queen","king","super king"};
                entry.Description="Australian mattress sizes: Single, Long Single, King Single, Double, Queen, King and Super King. Width and length shown when selected; no bed frame included.";
            }
            entry.Source="Original NEOSPACE collection; Tools/DecorSource/Blends and reproducible modelling recipes";
            entry.License="Original authored assets supplied with this project; no third-party source media";
            entry.Attribution="NEOSPACE original asset collection";
            entry.PrefabResourcePath="Decor/Prefabs/"+slug;
            entry.ThumbnailResourcePath="Decor/Thumbnails/"+slug;
            entry.Ready=true; entry.MissingReason="";
            string prefabPath=ResourcesRoot+"/Prefabs/"+slug+".prefab";
            if(entry.ChecklistNumber==18)
            {
                var socket=prefabRoot.AddComponent<DecorPlacementSocket>();
                socket.AcceptedAssetIds=new[]{"neospace.decor.flower-arrangement"};
                socket.LocalPosition=new Vector3(0,.025f,0);
            }
            PrefabUtility.SaveAsPrefabAsset(prefabRoot,prefabPath);
            foreach(var group in prefabRoot.GetComponentsInChildren<LODGroup>(true)) group.ForceLOD(0);
            prefabRoot.transform.localScale=Vector3.one*NeospaceUnits.Mm(1000f);
            Bounds b=WorldBounds(prefabRoot.GetComponentsInChildren<Renderer>());
            Render(cam,b,ResourcesRoot+"/Thumbnails/"+slug+".png",384,new Vector3(1.25f,.9f,1.6f));
            Render(cam,b,Evidence+"/views/"+entry.ChecklistNumber.ToString("00")+"_front.png",512,new Vector3(1.25f,.9f,1.6f));
            Render(cam,b,Evidence+"/views/"+entry.ChecklistNumber.ToString("00")+"_back.png",512,new Vector3(-1.3f,.75f,-1.6f));
            floor.SetActive(false);
            Render(cam,b,Evidence+"/views/"+entry.ChecklistNumber.ToString("00")+"_under.png",384,new Vector3(.65f,-1.3f,1.2f));
            floor.SetActive(true);
            foreach(var variant in variants)
            {
                entry.ApplyVariant(prefabRoot,variant.Id);
                Bounds vb=WorldBounds(prefabRoot.GetComponentsInChildren<Renderer>());
                Render(cam,vb,Evidence+"/views/"+entry.ChecklistNumber.ToString("00")+"_"+variant.Id+".png",384,new Vector3(1.25f,.9f,1.6f));
            }
            proof.items.RemoveAll(item=>item.number==entry.ChecklistNumber);
            proof.items.Add(new ItemProof { number=entry.ChecklistNumber,id=entry.Id,name=entry.Name,prefab=prefabPath,measuredMm=defaultMm,
                variants=variants.Select(v=>v.Id).ToArray(),lod0Triangles=triangles,materialSlots=slots });
            Object.DestroyImmediate(prefabRoot);
            Debug.Log("[Decor collection] Built " + entry.ChecklistNumber + " " + entry.Name + " / " + triangles + " triangles / " + variants.Count + " variants");
        }
        catalogue.DimensionNotes="Dimensions measured from the original imported default model in Unity, millimetres. Variants retain their authored real-world dimensions.";
        proof.items.Sort((a,b)=>a.number.CompareTo(b.number));
        File.WriteAllText(ResourcesRoot+"/decor-catalogue.json",JsonUtility.ToJson(catalogue,true));
        File.WriteAllText(Evidence+"/collection-proof.json",JsonUtility.ToJson(proof,true));
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach(var entry in catalogue.Entries.Where(e=>e.Ready))
        {
            var importer=(TextureImporter)AssetImporter.GetAtPath(ResourcesRoot+"/Thumbnails/"+entry.Id.Substring("neospace.decor.".Length)+".png");
            importer.textureType=TextureImporterType.Sprite; importer.spriteImportMode=SpriteImportMode.Single;
            importer.mipmapEnabled=false; importer.alphaIsTransparency=false; importer.maxTextureSize=512;
            importer.textureCompression=TextureImporterCompression.Compressed; importer.isReadable=false; importer.SaveAndReimport();
        }
        AssetDatabase.SaveAssets(); DecorLibrary.Reload(); DecorLibraryValidation.ValidateMenu();
        var validation=DecorLibraryValidation.Validate();
        if(validation.Errors>0) throw new InvalidOperationException("Collection validation errors: "+validation.Errors);
        Debug.Log("[Decor collection] Built "+proof.items.Count+" families; "+validation.Errors+" errors, "+validation.Warnings+" warnings.");
    }

    static void BuildMaterials()
    {
        Materials.Clear();
        var file=JsonUtility.FromJson<MaterialFile>(File.ReadAllText("Tools/DecorSource/materials.json"));
        foreach(var spec in file.materialList)
        {
            foreach(string suffix in new[]{"BaseColor","Normal","MetallicSmoothness"})
            {
                string path=Root+"/Textures/"+spec.name+"_"+suffix+".png";
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType=suffix=="Normal"?TextureImporterType.NormalMap:TextureImporterType.Default;
                importer.sRGBTexture=suffix=="BaseColor"; importer.mipmapEnabled=true; importer.isReadable=false;
                importer.wrapMode=TextureWrapMode.Repeat; importer.maxTextureSize=512;
                importer.textureCompression=TextureImporterCompression.CompressedHQ; importer.anisoLevel=4; importer.SaveAndReimport();
            }
            string matPath=Root+"/Materials/NSD_"+spec.name+".mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if(!mat) { mat=new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat,matPath); }
            mat.SetColor("_BaseColor",new Color(1,1,1,spec.alpha));
            mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/"+spec.name+"_BaseColor.png"));
            mat.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/"+spec.name+"_Normal.png"));
            mat.SetFloat("_BumpScale",.45f); mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"/Textures/"+spec.name+"_MetallicSmoothness.png"));
            mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.SetFloat("_Metallic",spec.metallic); mat.SetFloat("_Smoothness",1);
            mat.SetFloat("_Cull",spec.doubleSided?0:2); mat.enableInstancing=true;
            if(spec.alpha<1)
            {
                mat.SetFloat("_Surface",1); mat.SetFloat("_Blend",0); mat.SetFloat("_ZWrite",0);
                mat.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); mat.SetOverrideTag("RenderType","Transparent"); mat.renderQueue=3000;
                mat.SetShaderPassEnabled("ShadowCaster",false);
            }
            else { mat.SetFloat("_Surface",0); mat.SetFloat("_ZWrite",1); mat.renderQueue=2000; }
            EditorUtility.SetDirty(mat); Materials[mat.name]=mat;
        }
        AssetDatabase.SaveAssets();
    }

    static string DefaultVariantName(int number)
    {
        switch(number)
        {
            case 1: case 69:return "Closed";
            case 6: case 12: case 13: case 65:return "Folded";
            case 10: case 87:return "Queen";
            case 21:return "Ceramic mug";
            case 25:return "Plate";
            case 29:return "Coffee bag";
            case 33:return "Open";
            case 59:return "Cutting mat";
            case 64:return "Thread spool";
            case 81:return "250 mL";
            default:return "Default";
        }
    }

    static void ImportModel(string path)
    {
        var importer=(ModelImporter)AssetImporter.GetAtPath(path);
        importer.globalScale=1; importer.useFileScale=true; importer.bakeAxisConversion=true;
        importer.importCameras=false; importer.importLights=false; importer.importAnimation=false;
        importer.isReadable=false; importer.meshCompression=ModelImporterMeshCompression.Off;
        importer.importNormals=ModelImporterNormals.Import; importer.importTangents=ModelImporterTangents.CalculateMikk;
        importer.materialImportMode=ModelImporterMaterialImportMode.ImportStandard;
        foreach(var pair in Materials) importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material),pair.Key),pair.Value);
        importer.SaveAndReimport();
    }

    static Bounds LocalBounds(Transform root,IEnumerable<Renderer> renderers)
    {
        Bounds result=default; bool any=false;
        foreach(var r in renderers)
        {
            var b=r.localBounds; var matrix=root.worldToLocalMatrix*r.transform.localToWorldMatrix;
            for(int x=-1;x<=1;x+=2) for(int y=-1;y<=1;y+=2) for(int z=-1;z<=1;z+=2)
            {
                Vector3 p=matrix.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3(x,y,z)));
                if(!any){result=new Bounds(p,Vector3.zero);any=true;} else result.Encapsulate(p);
            }
        }
        return result;
    }

    static Bounds WorldBounds(IEnumerable<Renderer> renderers)
    {
        Bounds result=default;bool any=false;
        foreach(var renderer in renderers)
        { if(!any){result=renderer.bounds;any=true;}else result.Encapsulate(renderer.bounds); }
        return result;
    }

    static void Render(Camera cam,Bounds bounds,string path,int size,Vector3 direction)
    {
        float radius=Mathf.Max(bounds.size.magnitude*.5f,.008f);
        cam.transform.position=bounds.center+direction.normalized*radius*3.5f;
        cam.transform.LookAt(bounds.center); cam.orthographicSize=radius*1.13f;
        var rt=RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB,4);
        var previous=RenderTexture.active; cam.targetTexture=rt;
        cam.Render(); RenderTexture.active=rt;
        var image=new Texture2D(size,size,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,size,size),0,0); image.Apply(); File.WriteAllBytes(path,image.EncodeToPNG());
        Object.DestroyImmediate(image); cam.targetTexture=null; RenderTexture.active=previous; RenderTexture.ReleaseTemporary(rt);
    }
}
#endif
