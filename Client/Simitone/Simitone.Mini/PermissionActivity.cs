using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Widget;
using System;

namespace Simitone.Mini
{
    [Activity(Label = "Simitone Permissions", MainLauncher = true, NoHistory = true)]
    public class PermissionActivity : Activity
    {
        private bool _requested = false;

        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);
        }

        protected override void OnResume()
        {
            base.OnResume();
            CheckPermissions();
        }

        private void CheckPermissions()
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
            {
                if (!global::Android.OS.Environment.IsExternalStorageManager)
                {
                    if (!_requested)
                    {
                        _requested = true;
                        try
                        {
                            Intent intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission);
                            intent.AddCategory("android.intent.category.DEFAULT");
                            intent.SetData(global::Android.Net.Uri.Parse($"package:{PackageName}"));
                            StartActivity(intent);
                            Toast.MakeText(this, "Por favor permite el 'Acceso a todos los archivos' para que Simitone pueda leer los datos en /sdcard/Simitone", ToastLength.Long).Show();
                        }
                        catch (Exception)
                        {
                            Intent intent = new Intent(Settings.ActionManageAllFilesAccessPermission);
                            StartActivity(intent);
                        }
                    }
                    return;
                }
            }
            else
            {
                if (CheckSelfPermission(global::Android.Manifest.Permission.ReadExternalStorage) != global::Android.Content.PM.Permission.Granted ||
                    CheckSelfPermission(global::Android.Manifest.Permission.WriteExternalStorage) != global::Android.Content.PM.Permission.Granted)
                {
                    if (!_requested)
                    {
                        _requested = true;
                        RequestPermissions(new string[] {
                            global::Android.Manifest.Permission.ReadExternalStorage,
                            global::Android.Manifest.Permission.WriteExternalStorage
                        }, 1);
                    }
                    return;
                }
            }

            // Permissions granted, go to main game
            LaunchGame();
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, global::Android.Content.PM.Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (requestCode == 1)
            {
                if (grantResults.Length > 0 && grantResults[0] == global::Android.Content.PM.Permission.Granted)
                {
                    LaunchGame();
                }
                else
                {
                    Toast.MakeText(this, "Simitone necesita permisos de almacenamiento para cargar los datos del juego.", ToastLength.Long).Show();
                }
            }
        }

        private void LaunchGame()
        {
            var intent = new Intent(this, typeof(Activity1));
            intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.NewTask);
            StartActivity(intent);
            Finish();
        }
    }
}
