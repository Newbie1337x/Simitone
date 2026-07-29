using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Simitone.Mini;

public class Game1 : Game
{
    private GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;

    private string basePath = "/sdcard/Simitone";
    private string statusText = "Checking...";
    private bool foundFiles = false;

    public Game1()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    protected override void Initialize()
    {
        try
        {
            if (!System.IO.Directory.Exists(basePath))
            {
                System.IO.Directory.CreateDirectory(basePath);
            }
            
            string nomediaPath = System.IO.Path.Combine(basePath, ".nomedia");
            if (!System.IO.File.Exists(nomediaPath))
            {
                System.IO.File.WriteAllText(nomediaPath, "");
            }

            var dirs = System.IO.Directory.GetDirectories(basePath);
            var files = System.IO.Directory.GetFiles(basePath);
            if (dirs.Length > 0 || files.Length > 0)
            {
                foundFiles = true;
                statusText = $"Found {dirs.Length} folders and {files.Length} files.";
                System.Diagnostics.Debug.WriteLine($"[SIMITONE_MINI] SUCCESS: {statusText}");
                foreach(var d in dirs) System.Diagnostics.Debug.WriteLine($"[SIMITONE_MINI] DIR: {d}");
            }
            else
            {
                statusText = "Simitone folder is empty.";
                System.Diagnostics.Debug.WriteLine($"[SIMITONE_MINI] FAIL: {statusText}");
            }
        }
        catch (System.Exception ex)
        {
            statusText = ex.Message;
            System.Diagnostics.Debug.WriteLine($"[SIMITONE_MINI] ERROR: {statusText}");
        }

        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(foundFiles ? Color.DarkGreen : Color.DarkRed);
        base.Draw(gameTime);
    }
}
