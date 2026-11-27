using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

public static class AIImageInput
{
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenFileName
    {
        public int structSize;
        public IntPtr owner, instance;
        public string filter;
        public IntPtr customFilter;
        public int maxCustomFilter, filterIndex;
        public IntPtr file;
        public int maxFile;
        public IntPtr fileTitle;
        public int maxFileTitle;
        public string initialDir, title;
        public int flags;
        public short fileOffset, fileExtension;
        public string defaultExt;
        public IntPtr customData, hook;
        public string templateName;
        public IntPtr reserved;
        public int reservedInt, flagsEx;
    }
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetOpenFileNameW(ref OpenFileName dialog);
    [DllImport("user32.dll")]
    static extern IntPtr GetActiveWindow();
#endif
    public static string Pick()
    {
#if UNITY_EDITOR
        return UnityEditor.EditorUtility.OpenFilePanel("Choose a design reference", "", "jpg,jpeg,png");
#elif UNITY_STANDALONE_WIN
        IntPtr buffer = Marshal.AllocHGlobal(32768 * sizeof(char));
        try
        {
            Marshal.WriteInt16(buffer, 0);
            var dialog = new OpenFileName
            {
                structSize = Marshal.SizeOf<OpenFileName>(), owner = GetActiveWindow(),
                filter = "Images (JPG, PNG)\0*.jpg;*.jpeg;*.png\0\0", filterIndex = 1,
                file = buffer, maxFile = 32768, title = "Choose a design reference",
                flags = 0x00080000 | 0x00001000 | 0x00000800 | 0x00000008
            };
            return GetOpenFileNameW(ref dialog) ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
#else
        return null;
#endif
    }

    public static bool Load(string path, out Texture2D preview, out string base64, out string error)
    {
        preview = null; base64 = null; error = null;
        if (string.IsNullOrEmpty(path)) return false;
        Texture2D original = null;
        RenderTexture target = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 12 * 1024 * 1024)
                throw new ArgumentException("Choose a JPG or PNG image smaller than 12 MB.");
            string ext = info.Extension.ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg")
                throw new ArgumentException("Choose a JPG or PNG image.");
            byte[] bytes = File.ReadAllBytes(path);
            if (!ReadDimensions(bytes, out int sourceWidth, out int sourceHeight))
                throw new ArgumentException("This image could not be opened. Choose a valid JPG or PNG.");
            if (sourceWidth <= 0 || sourceHeight <= 0 || sourceWidth > 16384 || sourceHeight > 16384 || (long)sourceWidth * sourceHeight > 40000000)
                throw new ArgumentException("This image is too large. Export a smaller copy first.");
            original = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!original.LoadImage(bytes)) throw new ArgumentException("This image could not be opened.");
            if ((long)original.width * original.height > 40000000)
                throw new ArgumentException("This image is too large. Export a smaller copy first.");
            float factor = Mathf.Min(1f, 1536f / Mathf.Max(original.width, original.height));
            int width = Mathf.Max(1, Mathf.RoundToInt(original.width * factor));
            int height = Mathf.Max(1, Mathf.RoundToInt(original.height * factor));
            target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(original, target);
            RenderTexture.active = target;
            preview = new Texture2D(width, height, TextureFormat.RGB24, false);
            preview.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            preview.Apply();
            base64 = Convert.ToBase64String(preview.EncodeToJPG(88));
            return true;
        }
        catch (Exception e)
        {
            error = e is ArgumentException ? e.Message : "The image could not be read. Try a JPG or PNG saved on this PC.";
            if (preview != null) UnityEngine.Object.Destroy(preview);
            preview = null;
            return false;
        }
        finally
        {
            RenderTexture.active = previous;
            if (target != null) RenderTexture.ReleaseTemporary(target);
            if (original != null) UnityEngine.Object.Destroy(original);
        }
    }

    // Inspect image dimensions before asking the graphics decoder to allocate memory.
    static bool ReadDimensions(byte[] data, out int width, out int height)
    {
        width = height = 0;
        if (data.Length >= 24 && data[0] == 137 && data[1] == 80 && data[2] == 78 && data[3] == 71 &&
            data[4] == 13 && data[5] == 10 && data[6] == 26 && data[7] == 10 &&
            data[12] == 73 && data[13] == 72 && data[14] == 68 && data[15] == 82)
        {
            width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
            height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
            return true;
        }
        if (data.Length < 4 || data[0] != 255 || data[1] != 216) return false;
        int offset = 2;
        while (offset + 3 < data.Length)
        {
            if (data[offset++] != 255) return false;
            while (offset < data.Length && data[offset] == 255) offset++;
            if (offset >= data.Length) return false;
            int marker = data[offset++];
            if (marker == 217 || marker == 218) return false;
            if (marker == 1 || (marker >= 208 && marker <= 215)) continue;
            if (offset + 1 >= data.Length) return false;
            int length = (data[offset] << 8) | data[offset + 1];
            if (length < 2 || offset + length > data.Length) return false;
            if (marker >= 192 && marker <= 207 && marker != 196 && marker != 200 && marker != 204)
            {
                if (length < 8) return false;
                height = (data[offset + 3] << 8) | data[offset + 4];
                width = (data[offset + 5] << 8) | data[offset + 6];
                return true;
            }
            offset += length;
        }
        return false;
    }
}
