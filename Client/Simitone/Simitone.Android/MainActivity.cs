using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Xna.Framework;
using Simitone.Client;

namespace Simitone.Android
{
    [Activity(
        Label = "Simitone",
        AlwaysRetainTaskState = true,
        LaunchMode = LaunchMode.SingleInstance,
        ScreenOrientation = ScreenOrientation.UserLandscape,
        MaxAspectRatio = 4.0f, //without this MIUI letterboxes the window on tall phones, and touch/draw origins stop matching
        ResizeableActivity = true,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize
    )]
    public class MainActivity : Microsoft.Xna.Framework.AndroidGameActivity
    {
        private SimitoneGame _game;
        private View _view;

        private void GoImmersive()
        {
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
                    Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
                Window.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.KeepScreenOn);
                Window.DecorView.SystemUiFlags = (SystemUiFlags)(
                    (int)SystemUiFlags.ImmersiveSticky | (int)SystemUiFlags.HideNavigation | (int)SystemUiFlags.Fullscreen |
                    (int)SystemUiFlags.LayoutStable | (int)SystemUiFlags.LayoutHideNavigation | (int)SystemUiFlags.LayoutFullscreen);
            }
            catch { }
        }

        public override void OnWindowFocusChanged(bool hasFocus)
        {
            base.OnWindowFocusChanged(hasFocus);
            if (hasFocus) GoImmersive();
        }

        protected override void OnCreate(Bundle bundle)
        {
            base.OnCreate(bundle);
            GoImmersive();

            string path = global::Android.OS.Environment.ExternalStorageDirectory.AbsolutePath + "/Simitone/";
            
            FSO.Common.FSOEnvironment.GLVer = 3;
            FSO.Common.FSOEnvironment.ContentDir = "Content/";
            FSO.Common.FSOEnvironment.GFXContentDir = "Content/Android/";
            FSO.Common.FSOEnvironment.UserDir = path + "/";
            System.IO.Directory.CreateDirectory(FSO.Common.FSOEnvironment.UserDir);
            FSO.Common.FSOEnvironment.Linux = false;
            FSO.Common.FSOEnvironment.DirectX = false;
            FSO.Common.FSOEnvironment.SoftwareDepth = true;
            FSO.Common.FSOEnvironment.UseMRT = false;
            FSO.Common.FSOEnvironment.SoftwareKeyboard = true;
            FSO.Common.FSOEnvironment.GameThread = System.Threading.Thread.CurrentThread;
            FSO.Common.FSOEnvironment.EnableNPOTMip = false;
            FSO.Common.FSOEnvironment.TexCompress = false;
            FSO.Common.FSOEnvironment.TexCompressSupport = false;
            //experimental: enable3d.txt turns on the 3D-capable pipeline (the game then starts in Full3D, as on PC)
            FSO.Common.FSOEnvironment.Enable3D = System.IO.File.Exists(System.IO.Path.Combine(path, "enable3d.txt"));
            FSO.Files.ImageLoader.UseSoftLoad = false;
            // GLES has min/max blending, but MonoGame 3.8.4 refuses BlendFunction.Min/Max there; advanced lighting needs them.
            FSO.Common.Utils.GLBlendEmulation.Enabled = true;
            FSO.LotView.BlueprintChanges.TimeOfDayStep = 0.0015; //~2 game minutes between lighting updates: each step is a tiny change of tone (0.004 made the floor visibly pulse); the tiles redraw it in the background
            FSO.LotView.WorldStatic.AmortizedRegen = System.IO.File.Exists(System.IO.Path.Combine(path, "amortize.txt")); //static surface redrawn over several frames into a second buffer
            //static surface as a cache of world blocks (smooth camera movement, no big redraws). On by default; notiled.txt turns it off.
            FSO.LotView.WorldStatic.TiledStatic = !System.IO.File.Exists(System.IO.Path.Combine(path, "notiled.txt"));
            //full resolution sprites at every zoom (mipmapped when reduced) with a really scaled view (continuous zoom); nohighres.txt turns it off
            FSO.Common.FSOEnvironment.HighResZoom = !System.IO.File.Exists(System.IO.Path.Combine(path, "nohighres.txt")); //on by default
            FSO.Common.Utils.PPXDepthEngine.EdgeAA = !System.IO.File.Exists(System.IO.Path.Combine(path, "noaa.txt")); //FXAA on the world image; noaa.txt turns it off
            FSO.LotView.WorldStatic.DumpSurfaces = System.IO.File.Exists(System.IO.Path.Combine(path, "dumpsurf.txt"));
            if (FSO.LotView.WorldStatic.DumpSurfaces) FSO.Common.Utils.FrameProfiler.Enabled = true;
            FSO.LotView.WorldStatic.PartialUpdates = System.IO.File.Exists(System.IO.Path.Combine(path, "partial.txt")); //experimental, off unless partial.txt exists
            FSO.Common.Utils.FrameProfiler.Enabled = true; FSO.Common.Utils.FrameProfiler.SyncGpu = System.IO.File.Exists(System.IO.Path.Combine(path, "gpusync.txt")); //worst-case section times are added to the FPS log line

            try
            {
                string logStr = $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss}] Simitone Android Starting...\r\nGLVer: {FSO.Common.FSOEnvironment.GLVer}\r\nUseMRT: {FSO.Common.FSOEnvironment.UseMRT}\r\nSoftwareDepth: {FSO.Common.FSOEnvironment.SoftwareDepth}\r\nGFXContentDir: {FSO.Common.FSOEnvironment.GFXContentDir}\r\n";
                System.IO.File.AppendAllText(System.IO.Path.Combine(FSO.Common.FSOEnvironment.UserDir, "startup_log.txt"), logStr);
            }
            catch { }

            if (FSO.Client.GlobalSettings.Default.LanguageCode == 0) FSO.Client.GlobalSettings.Default.LanguageCode = 1;
            FSO.Files.Formats.IFF.Chunks.STR.DefaultLangCode = (FSO.Files.Formats.IFF.Chunks.STRLangCode)FSO.Client.GlobalSettings.Default.LanguageCode;
            FSO.Client.GlobalSettings.Default.StartupPath = path;
            FSO.Client.GlobalSettings.Default.TS1HybridEnable = true;
            FSO.Client.GlobalSettings.Default.TS1HybridPath = path;
            FSO.Client.GlobalSettings.Default.ClientVersion = "0";
            //refresh.txt (60, 90 or 120): frame rate the game runs at and asks the display for. 60 by default.
            int refreshHz = 60;
            try
            {
                var rf = path + "refresh.txt";
                if (System.IO.File.Exists(rf)) refreshHz = System.Math.Max(30, System.Math.Min(144, int.Parse(System.IO.File.ReadAllText(rf).Trim())));
            }
            catch { }
            FSO.Client.GlobalSettings.Default.TargetRefreshRate = refreshHz;
            try
            {
                var lp = Window.Attributes;
                lp.PreferredRefreshRate = refreshHz;
                Window.Attributes = lp;
            }
            catch { }
            //0 = simple ambient light (no shadows, cheapest, looks cleanest on Android), 1-3 = advanced lighting (Windows uses 3).
            //Advanced lighting works (see ANDROID_PORT_NOTES.md) but its shadows still look off, so it is opt-in via lightmode.txt below.
            FSO.Client.GlobalSettings.Default.LightingMode = 0;
            try
            {
                //debug aid: put a number 0-3 in /sdcard/Simitone/lightmode.txt to override the lighting mode without rebuilding
                var lm = System.IO.Path.Combine(path, "lightmode.txt");
                if (System.IO.File.Exists(lm)) FSO.Client.GlobalSettings.Default.LightingMode = int.Parse(System.IO.File.ReadAllText(lm).Trim());
            }
            catch { }
            
            FSO.Files.ImageLoaderHelpers.BitmapFunction = BitmapReader;

            _game = new SimitoneGame();
            _view = _game.Services.GetService(typeof(View)) as View;

            SetContentView(_view);
            _game.Run();
        }

        public static System.Tuple<byte[], int, int> BitmapReader(System.IO.Stream str)
        {
            var bmp = global::Android.Graphics.BitmapFactory.DecodeStream(str);
            if (bmp == null) return null;
            
            int w = bmp.Width;
            int h = bmp.Height;
            int[] pixels = new int[w * h];
            bmp.GetPixels(pixels, 0, w, 0, 0, w, h);
            
            byte[] bytes = new byte[pixels.Length * 4];
            for (int i = 0; i < pixels.Length; i++)
            {
                int c = pixels[i];
                bytes[i * 4 + 0] = (byte)((c >> 16) & 0xFF); // R
                bytes[i * 4 + 1] = (byte)((c >> 8) & 0xFF);  // G
                bytes[i * 4 + 2] = (byte)(c & 0xFF);         // B
                bytes[i * 4 + 3] = (byte)((c >> 24) & 0xFF); // A
            }
            
            bmp.Recycle();
            return new System.Tuple<byte[], int, int>(bytes, w, h);
        }
    }
}
