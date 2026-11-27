#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

/// <summary>
/// Builds a real NEOSPACE three-bay workbench and shelving through the existing
/// placement/slot APIs, furnishes their actual panels, then exports and replays
/// the ordinary editable configuration. Only evidence files are written.
/// </summary>
public static class DecorFurnishedShowcaseRegression
{
    const string OutputDirectory = "projects/configurator/validation/decor-collection";

    readonly struct Prop
    {
        public readonly int Number, Surface;
        public readonly float X, Z, Yaw, Lift;
        public readonly string Label;
        public Prop(int number,int surface,float x,float z,float yaw=180f,float lift=0f,string label=null)
        { Number=number;Surface=surface;X=x;Z=z;Yaw=yaw;Lift=lift;Label=label; }
    }

    public static IEnumerator RunAll(Action<string> failure)
    {
        if (DecorLibrary.AvailableCount < DecorLibrary.RequiredInventoryCount)
        {
            Debug.Log("[Decor furnished showcase] Deferred: all 94 registered assets must be available first.");
            yield break;
        }
        var build=Object.FindFirstObjectByType<BuildController>();
        var history=Object.FindFirstObjectByType<BuildHistory>();
        var panelManager=build != null ? build.panelSlotManager : null;
        if (build == null || history == null || panelManager == null || build.partDatabase == null)
        { failure("Decor furnished showcase requires the loaded workflow scene and its real part/slot catalogue.");yield break; }

        int checks=0,failed=0;
        var notes=new List<string>();
        void Check(bool pass,string label)
        {
            checks++;
            if (!pass) { failed++;failure("Decor furnished showcase: "+label);notes.Add("FAIL: "+label); }
        }
        foreach (string part in new[]{"V9","V17","H11","H7"})
            Check(PartRegistry.TryGetCode(part,out _) && build.partDatabase.GetRealPrefab(part) != null,
                "required original structural part "+part+" is registered and available");
        if (failed>0) yield break;

        var mode=Object.FindFirstObjectByType<SpaceModeController>();
        if (SpaceModeController.Active && mode != null) mode.ExitSpaceMode();
        SpacePlanningUI.Hide();
        Object.FindFirstObjectByType<TemplateSession>()?.SetTool(GuidedTemplateTool.None);
        build.SetCurrentPart(null);
        var decorController=DecorController.Ensure();
        decorController.CancelPlacement();decorController.Select(null);
        var finish=FinishController.Ensure();
        bool previousFinish=finish.IsOn;
        bool previousSuspended=BuildHistory.Suspended;
        Camera previousCamera=build.cam;
        GameObject captureCameraObject=null;
        BuildHistory.Suspended=false;
        finish.SetOn(false,announce:false);
        history.ClearAll();
        yield return Frames(6);
        BuildHistory.Suspended=true;

        try
        {
            Quaternion Rotation(string part)
            {
                Quaternion q=Quaternion.Euler(build.v3RotationEuler);
                if (build.partDatabase.TryGet(part,out var entry) && entry.overrideVPlacement)
                    q=Quaternion.Euler(entry.vRotationEuler);
                return q;
            }

            // Three adjoining H11 × H7 bays, 1056 × 704 mm between post axes.
            // Shared post lines and shared side rails are instantiated only once.
            var poses=new List<TemplatePartPose>();
            for (int x=0;x<4;x++)
            for (int z=0;z<2;z++)
                poses.Add(new TemplatePartPose("V9",Mm(x*1056,0,z*704),Rotation("V9"),"decor showcase workbench"));
            // A separate shelf at the rear leaves a 528 mm gap behind the desk.
            for (int x=0;x<2;x++)
            for (int z=0;z<2;z++)
                poses.Add(new TemplatePartPose("V17",Mm(x*1056,0,1232+z*704),Rotation("V17"),"decor showcase shelving"));
            var result=build.PlacePartsBatch(poses,seatVerticalsOnFloor:true,validateOverlap:false);
            Check(result.Placed==12 && result.Instances != null && result.Instances.Count==12,
                "the real catalogue places eight workbench posts and four shelf posts");
            if (result.Instances == null || result.Instances.Count != 12) yield break;
            yield return Frames(2);
            var axes=new Vector3[12];
            var baseY=new float[12];
            for (int i=0;i<result.Instances.Count;i++)
            {
                bool found=FrameOverlapResolver.TryBuildRecord(result.Instances[i].transform,out var record);
                Check(found,"structural post "+i+" exposes its actual connection axis");
                if (!found) yield break;
                axes[i]=new Vector3(record.Center.x,0,record.Center.z);
                baseY[i]=Mathf.Min(record.EndA.y,record.EndB.y);
            }
            var edgeKeys=new HashSet<string>();
            var desiredSurfaceCentres=new List<Vector3>();
            for (int bay=0;bay<3;bay++)
            {
                var corners=new[]{axes[bay*2],axes[(bay+1)*2],axes[(bay+1)*2+1],axes[bay*2+1]};
                float top=baseY[bay*2]+8*NeospaceUnits.ModuleMeters;
                PlaceRing(build,corners,top,11,7,edgeKeys,Check);
                Vector3 centre=(corners[0]+corners[1]+corners[2]+corners[3])*.25f;centre.y=top;
                desiredSurfaceCentres.Add(centre);
            }
            var shelfCorners=new[]{axes[8],axes[10],axes[11],axes[9]};
            foreach (int row in new[]{4,10,16})
            {
                float top=baseY[8]+row*NeospaceUnits.ModuleMeters;
                // The same validated H7 span and post-hole orientation as the
                // desk is used here. (H5 used to be unplaceable through the
                // strict connector pipeline: its prefab's mesh node carried a
                // stray 90° roll that swung the rendered body 842 mm off its
                // collider and pegs, so the span centre check refused every
                // pose. The prefab has since been repaired.)
                PlaceRing(build,shelfCorners,top,11,7,edgeKeys,Check);
                Vector3 centre=(shelfCorners[0]+shelfCorners[1]+shelfCorners[2]+shelfCorners[3])*.25f;centre.y=top;
                desiredSurfaceCentres.Add(centre);
            }
            if (failed>0) yield break;
            yield return Frames(2);
            panelManager.RebuildConnectionsAndRescanSlots();
            var surfaces=new List<GameObject>();
            foreach (Vector3 centre in desiredSurfaceCentres)
            {
                PanelSlotHandle nearest=null;float best=NeospaceUnits.Mm(30);
                foreach (PanelSlotHandle slot in Object.FindObjectsByType<PanelSlotHandle>(FindObjectsSortMode.None))
                {
                    if (Mathf.Abs(slot.normal.y)<.98f) continue;
                    float distance=Vector3.Distance(slot.center,centre);
                    if (distance<best) {best=distance;nearest=slot;}
                }
                GameObject panel=nearest != null ? panelManager.PlacePanel(nearest,nearest.normal.y>=0 ? 1 : -1) : null;
                Check(panel != null,"a genuine detected horizontal slot receives its tabletop / shelf panel at "+DecorScene.ToMetres(centre));
                if (panel == null) yield break;
                surfaces.Add(panel);
                // Per-panel appearance is part of the saved configuration and
                // does not change global palette preferences.
                PartColorTag.SetPanelColor(panel,PartColor.Of(FinishStyle.CodeOf(surfaces.Count<=3 ? "ivory" : "sage")),notify:false);
            }
            foreach (BeamConnections beam in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
                PartColorTag.SetWholeFrameColor(beam.transform.root,PartColor.Of(FinishStyle.CodeOf("silver")),notify:false);
            PartColorTag.NotifyChanged();
            finish.SetOn(true,announce:false);
            finish.RefreshNow();
            yield return new WaitForSecondsRealtime(.5f);

            // Each position is relative to its real panel centre. The desktop
            // is composed left-to-right as study, electronics bench and printer
            // station. Rear shelves hold reference material and accessories.
            var props=new[]
            {
                new Prop(33,0,-.095f,.095f,180,0,"Laptop"),
                new Prop(48,0,-.365f,.10f,180,0,"Desk task light"),
                new Prop(17,0,.362f,.20f,180,0,"Desk plant"),
                new Prop(2,0,.255f,-.17f,169,0,"Notebook"),
                new Prop(4,0,.242f,-.177f,170,.018f,"Pens on notebook"),
                new Prop(21,0,-.292f,-.195f,170,0,"Coffee cup"),
                new Prop(37,0,.042f,-.205f,167,0,"Phone"),
                new Prop(44,0,.225f,.04f,180,0,"Laptop dock"),
                new Prop(59,1,-.02f,-.038f,180,0,"ESD work mat"),
                new Prop(62,1,-.040f,-.02f,168,.005f,"Circuit board on mat"),
                new Prop(53,1,.045f,-.162f,190,.005f,"Digital calliper"),
                new Prop(54,1,-.185f,-.08f,172,.005f,"Screwdriver"),
                new Prop(60,1,.315f,.185f,180,0,"Soldering station"),
                new Prop(61,1,-.333f,.16f,182,0,"Multimeter"),
                new Prop(55,1,-.283f,-.228f,192,0,"Precision pliers"),
                new Prop(58,1,.348f,-.203f,180,0,"Fixings"),
                new Prop(90,2,-.09f,.039f,180,0,"FDM printer"),
                new Prop(51,2,.343f,.184f,180,0,"Spare filament"),
                new Prop(52,2,.305f,-.214f,160,0,"Printed sample"),
                new Prop(78,2,-.317f,-.245f,168,0,"Safety eyewear"),
                new Prop(1,3,-.275f,.015f,180,0,"Reference books"),
                new Prop(69,3,.234f,.005f,180,0,"Stored components carton"),
                new Prop(3,4,-.28f,.012f,180,0,"Document file"),
                new Prop(43,4,.247f,.015f,180,0,"Project camera"),
                new Prop(35,4,-.004f,.015f,180,0,"Headphones"),
                new Prop(17,5,-.28f,.06f,180,0,"Shelf plant"),
                new Prop(32,5,.22f,.075f,180,0,"Studio clock"),
                new Prop(18,5,.012f,.056f,180,0,"Ceramic vase")
            };
            var created=new Dictionary<string,DecorInstance>();
            int serial=0;
            foreach (Prop prop in props)
            {
                DecorAssetDefinition definition=null;
                foreach (var entry in DecorLibrary.Entries) if (entry.ChecklistNumber==prop.Number) {definition=entry;break;}
                Check(definition != null && definition.IsAvailable,"showcase asset "+prop.Number+" is available");
                if (definition==null || !definition.IsAvailable) continue;
                GameObject support=surfaces[prop.Surface];
                Check(WorldBounds(support,out Bounds bounds),"support panel has real rendered bounds");
                Vector3 position=bounds.center+DecorScene.FromMetres(prop.X,0,prop.Z);
                position.y=bounds.max.y+NeospaceUnits.Mm(prop.Lift*1000f);
                Vector3 metres=DecorScene.ToMetres(position);
                Quaternion rotation=Quaternion.Euler(0,prop.Yaw,0);
                var record=new DecorRecord
                {
                    InstanceId="showcase-"+(++serial).ToString("D2"),AssetId=definition.Id,
                    X=metres.x,Y=metres.y,Z=metres.z,
                    RotationX=rotation.x,RotationY=rotation.y,RotationZ=rotation.z,RotationW=rotation.w
                };
                DecorInstance item=DecorScene.Create(record);
                yield return Until(()=>item != null && !item.IsLoading,150);
                Check(item != null && !item.IsMissing,prop.Label+" loads its actual model");
                if (item == null || item.IsMissing) continue;
                if (item.TryBounds(out Bounds actual))
                    item.transform.position+=Vector3.up*(position.y-actual.min.y);
                item.AttachTo(support.transform,Vector3.up);
                created[prop.Label]=item;
            }
            // Accessories lying on another prop carry a real nested attachment.
            AttachNested(created,"Pens on notebook","Notebook");
            AttachNested(created,"Circuit board on mat","ESD work mat");
            AttachNested(created,"Digital calliper","ESD work mat");
            AttachNested(created,"Screwdriver","ESD work mat");
            decorController.Select(null);
            DecorScene.NotifyChanged();
            Physics.SyncTransforms();
            yield return Frames(3);
            Check(created.Count==props.Length,"all 28 planned real props furnish the workbench and shelves");
            foreach (var pair in created)
                Check(pair.Value != null && !pair.Value.IsMissing && !string.IsNullOrEmpty(pair.Value.Record.SurfaceId),
                    pair.Key+" remains editable and has a saved surface attachment");

            Directory.CreateDirectory(OutputDirectory);
            string code=ConfigurationCode.Encode(build);
            ConfigurationModel model=ConfigurationCodec.Decode(code);
            Check(model.Decor.Count==props.Length && model.Beams.Count>12 && model.Panels.Count==6,
                "the ordinary saved design contains actual NEOSPACE structure, six panels and 28 decor records");
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase.ns1"),code+"\n");
            notes.Add("Editable design: furnished-showcase.ns1; "+model.Beams.Count+" original structural parts, "+model.Panels.Count+" panels, "+model.Decor.Count+" decor instances.");
            notes.Add("Scene composition: three adjacent 1056 × 704 mm desk bays; separate 1056 × 704 mm rear shelving. All supporting furniture uses original project beams, actual detected panel slots and the existing finish generator. The shelf uses validated H7 depth rails.");

            captureCameraObject=new GameObject("Disposable furnished showcase camera",typeof(Camera));
            Camera camera=captureCameraObject.GetComponent<Camera>();
            if (previousCamera != null) camera.CopyFrom(previousCamera);
            camera.enabled=false;camera.targetTexture=null;camera.orthographic=false;
            camera.cullingMask=~0;
            var cameraData=captureCameraObject.AddComponent<UniversalAdditionalCameraData>();
            var sourceData=previousCamera != null ? previousCamera.GetComponent<UniversalAdditionalCameraData>() : null;
            if (sourceData != null) EditorUtility.CopySerialized(sourceData,cameraData);
            cameraData.renderType=CameraRenderType.Base;
            cameraData.cameraStack?.Clear();
            camera.fieldOfView=34;camera.nearClipPlane=.05f;camera.farClipPlane=NeospaceUnits.Mm(40000);
            camera.aspect=1.6f;
            camera.transform.position=DecorScene.FromMetres(4.50f,2.95f,-3.25f);
            camera.transform.LookAt(DecorScene.FromMetres(1.52f,.81f,.64f));
            Check(Capture(camera,"furnished-showcase.png",notes),"the furnished design renders at 1600 × 1000 using the real scene lighting");

            BuildHistory.Suspended=false;
            history.ClearAll();
            yield return Frames(6);
            Check(DecorScene.Capture().Count==0,"closing the showcase clears its live decor objects");
            BuildHistory.Suspended=true;
            bool done=false;
            ConfigurationRestorer.Report report=default;
            var restorer=ConfigurationCode.GetOrCreateRestorer(build);
            restorer.Restore(ConfigurationCodec.Decode(File.ReadAllText(Path.Combine(OutputDirectory,"furnished-showcase.ns1")).Trim()),
                value=>{report=value;done=true;});
            yield return Until(()=>done,300);
            yield return Until(AllDecorLoaded,300);
            finish.RefreshNow();
            yield return Frames(4);
            Check(done && report.Succeeded && report.DecorUnavailable==0,"the existing restorer reopens the exported furnished design");
            string reopenedCode=ConfigurationCode.Encode(build);
            ConfigurationModel reopened=ConfigurationCodec.Decode(reopenedCode);
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase-before.json"),DiagnosticJson(model));
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase-after.json"),DiagnosticJson(reopened));
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase-restored.ns1"),reopenedCode+"\n");
            var differences=new List<string>();
            CompareFields(model,reopened,"configuration",differences);
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase-roundtrip-diff.txt"),
                differences.Count==0 ? "No decoded field differences." : string.Join("\n",differences));
            if (differences.Count>0) notes.Add("Round-trip diagnostics: "+differences.Count+
                " exact field differences; see furnished-showcase-roundtrip-diff.txt and before/after JSON.");
            Check(reopenedCode==code,"reopened structure, appearances, attachments and decor poses match the saved design exactly");
            foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            {
                decorController.Select(item);
                Check(!item.IsMissing && decorController.Selected==item,"restored furnished item "+item.InstanceId+" remains selectable");
            }
            decorController.Select(null);
            Check(Capture(camera,"furnished-showcase-restored.png",notes),"the reopened editable design renders from the same camera");
            notes.Add("Both images use the original workflow scene's lighting, floor and render pipeline. No extra lights, fabricated asset images or replacement decor were used.");
        }
        finally
        {
            decorController.CancelPlacement();decorController.Select(null);
            if (captureCameraObject != null) Object.Destroy(captureCameraObject);
            build.cam=previousCamera;
            BuildHistory.Suspended=false;
            finish.SetOn(false,announce:false);
            history.ClearAll();
            notes.Insert(0,"Furnished showcase: "+checks+" checks, "+failed+" failures.");
            Directory.CreateDirectory(OutputDirectory);
            File.WriteAllText(Path.Combine(OutputDirectory,"furnished-showcase-verification.txt"),string.Join("\n",notes));
        }
        yield return Frames(6);
        finish.SetOn(previousFinish,announce:false);
        BuildHistory.Suspended=previousSuspended;
        Debug.Log("[Decor furnished showcase] "+checks+" checks, "+failed+" failures. Editable design and actual scene images: "+OutputDirectory);
    }

    static void PlaceRing(BuildController build,Vector3[] corners,float y,int width,int depth,
        HashSet<string> edges,Action<bool,string> check)
    {
        int[] sizes={width,depth,width,depth};
        for (int i=0;i<4;i++)
        {
            Vector3 a=corners[i],b=corners[(i+1)%4];a.y=b.y=y;
            string ka=PointKey(a),kb=PointKey(b);
            string edge=string.CompareOrdinal(ka,kb)<0 ? ka+"/"+kb : kb+"/"+ka;
            if (!edges.Add(edge)) continue;
            bool placed=build.TryPlaceConnectorSpan("H"+sizes[i],a,b,out string reason);
            check(placed,"real H"+sizes[i]+" connector spans its post holes: "+reason);
        }
    }

    static string PointKey(Vector3 p) => Mathf.RoundToInt(NeospaceUnits.ToMm(p.x))+","+
        Mathf.RoundToInt(NeospaceUnits.ToMm(p.y))+","+Mathf.RoundToInt(NeospaceUnits.ToMm(p.z));
    static Vector3 Mm(float x,float y,float z) => new Vector3(NeospaceUnits.Mm(x),NeospaceUnits.Mm(y),NeospaceUnits.Mm(z));

    static void AttachNested(Dictionary<string,DecorInstance> items,string childName,string parentName)
    {
        if (items.TryGetValue(childName,out var child) && items.TryGetValue(parentName,out var parent))
            child.AttachTo(parent.transform,Vector3.up);
    }

    static bool WorldBounds(GameObject subject,out Bounds bounds)
    {
        bounds=default;bool found=false;
        foreach (Renderer renderer in subject.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            if (!found) {bounds=renderer.bounds;found=true;} else bounds.Encapsulate(renderer.bounds);
        }
        return found;
    }

    static bool Capture(Camera camera,string filename,List<string> notes)
    {
        if (SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)
        {notes.Add(filename+": unavailable because Unity reports a null graphics device.");return false;}
        const int width=1600,height=1000;
        RenderTexture texture=null;Texture2D image=null;
        RenderTexture previous=RenderTexture.active;
        var canvasStates=new Dictionary<Canvas,bool>();
        try
        {
            foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {canvasStates[canvas]=canvas.enabled;canvas.enabled=false;}
            texture=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32){antiAliasing=4};
            texture.Create();camera.targetTexture=texture;
            camera.Render();RenderTexture.active=texture;
            image=new Texture2D(width,height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
            File.WriteAllBytes(Path.Combine(OutputDirectory,filename),image.EncodeToPNG());
            notes.Add(filename+": 1600 × 1000, actual Unity scene rendering.");return true;
        }
        catch (Exception exception)
        {notes.Add(filename+": render failed: "+exception.Message);return false;}
        finally
        {
            RenderTexture.active=previous;camera.targetTexture=null;
            foreach (var pair in canvasStates) if (pair.Key != null) pair.Key.enabled=pair.Value;
            if (texture != null) {texture.Release();Object.Destroy(texture);}
            if (image != null) Object.Destroy(image);
        }
    }

    static bool AllDecorLoaded()
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (item.IsLoading) return false;
        return true;
    }

    // Diagnostics intentionally preserve round-trip float precision and bit
    // patterns. A positional tolerance must never hide a persistence failure.
    static string DiagnosticJson(object value)
    {
        var output=new StringBuilder();
        WriteDiagnosticJson(output,value,0);
        return output.ToString();
    }

    static void WriteDiagnosticJson(StringBuilder output,object value,int depth)
    {
        if (value==null) {output.Append("null");return;}
        if (value is string text) {output.Append('"').Append(Escape(text)).Append('"');return;}
        if (value is bool flag) {output.Append(flag ? "true" : "false");return;}
        if (value is float single) {output.Append(single.ToString("R",CultureInfo.InvariantCulture));return;}
        if (value is double number) {output.Append(number.ToString("R",CultureInfo.InvariantCulture));return;}
        Type type=value.GetType();
        if (type.IsEnum) {output.Append(Convert.ToInt32(value,CultureInfo.InvariantCulture));return;}
        if (type.IsPrimitive || value is decimal) {output.Append(Convert.ToString(value,CultureInfo.InvariantCulture));return;}
        if (value is IList list)
        {
            output.Append('[');
            for (int i=0;i<list.Count;i++)
            {
                if (i>0) output.Append(',');
                output.Append('\n').Append(' ',(depth+1)*2);WriteDiagnosticJson(output,list[i],depth+1);
            }
            if (list.Count>0) output.Append('\n').Append(' ',depth*2);
            output.Append(']');return;
        }
        output.Append('{');
        FieldInfo[] fields=type.GetFields(BindingFlags.Public|BindingFlags.Instance);
        Array.Sort(fields,(a,b)=>string.CompareOrdinal(a.Name,b.Name));
        for (int i=0;i<fields.Length;i++)
        {
            if (i>0) output.Append(',');
            output.Append('\n').Append(' ',(depth+1)*2).Append('"').Append(Escape(fields[i].Name)).Append("\": ");
            WriteDiagnosticJson(output,fields[i].GetValue(value),depth+1);
        }
        if (fields.Length>0) output.Append('\n').Append(' ',depth*2);
        output.Append('}');
    }

    static string Escape(string value) => value.Replace("\\","\\\\").Replace("\"","\\\"")
        .Replace("\n","\\n").Replace("\r","\\r").Replace("\t","\\t");

    static void CompareFields(object before,object after,string path,List<string> differences)
    {
        if (before==null || after==null)
        {if (!Equals(before,after)) differences.Add(path+": "+DiagnosticJson(before)+" -> "+DiagnosticJson(after));return;}
        if (before is float a && after is float b)
        {
            int abits=BitConverter.ToInt32(BitConverter.GetBytes(a),0),bbits=BitConverter.ToInt32(BitConverter.GetBytes(b),0);
            if (abits!=bbits) differences.Add(path+": "+a.ToString("R",CultureInfo.InvariantCulture)+" [0x"+abits.ToString("X8")+
                "] -> "+b.ToString("R",CultureInfo.InvariantCulture)+" [0x"+bbits.ToString("X8")+
                "]; delta "+((double)b-a).ToString("R",CultureInfo.InvariantCulture));
            return;
        }
        if (before is IList left && after is IList right)
        {
            if (left.Count!=right.Count) differences.Add(path+".Count: "+left.Count+" -> "+right.Count);
            for (int i=0;i<Math.Min(left.Count,right.Count);i++) CompareFields(left[i],right[i],path+"["+i+"]",differences);
            return;
        }
        Type type=before.GetType();
        if (type.IsPrimitive || type.IsEnum || before is string || before is decimal)
        {if (!Equals(before,after)) differences.Add(path+": "+DiagnosticJson(before)+" -> "+DiagnosticJson(after));return;}
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public|BindingFlags.Instance))
            CompareFields(field.GetValue(before),field.GetValue(after),path+"."+field.Name,differences);
    }

    static IEnumerator Frames(int count) {for (int i=0;i<count;i++)yield return null;}
    static IEnumerator Until(Func<bool> predicate,int frames) {for(int i=0;i<frames && !predicate();i++)yield return null;}
}
#endif
