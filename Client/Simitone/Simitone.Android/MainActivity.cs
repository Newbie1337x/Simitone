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
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize
    )]
    public class MainActivity : Microsoft.Xna.Framework.AndroidGameActivity
    {
        private SimitoneGame _game;
        private View _view;

        protected override void OnCreate(Bundle bundle)
        {
            base.OnCreate(bundle);

            string path = global::Android.OS.Environment.ExternalStorageDirectory.AbsolutePath + "/Simitone/";
            
            FSO.Common.FSOEnvironment.GLVer = 3;
            FSO.Common.FSOEnvironment.ContentDir = "Content/";
            FSO.Common.FSOEnvironment.GFXContentDir = "Content/Android/";
            FSO.Common.FSOEnvironment.UserDir = path + "/";
            System.IO.Directory.CreateDirectory(FSO.Common.FSOEnvironment.UserDir);
            FSO.Common.FSOEnvironment.Linux = false;
            FSO.Common.FSOEnvironment.DirectX = false;
            FSO.Common.FSOEnvironment.SoftwareDepth = false;
            FSO.Common.FSOEnvironment.UseMRT = true;
            FSO.Common.FSOEnvironment.SoftwareKeyboard = true;
            FSO.Common.FSOEnvironment.GameThread = System.Threading.Thread.CurrentThread;
            FSO.Common.FSOEnvironment.EnableNPOTMip = false;
            FSO.Common.FSOEnvironment.TexCompress = false;
            FSO.Common.FSOEnvironment.TexCompressSupport = false;
            FSO.Common.FSOEnvironment.Enable3D = false;
            FSO.Files.ImageLoader.UseSoftLoad = false;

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
            FSO.Client.GlobalSettings.Default.TargetRefreshRate = 60;
            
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
