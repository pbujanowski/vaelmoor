using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Vaelmoor;

/// <summary>
/// Root MonoGame application. Systems and scenes are registered in later tasks.
/// </summary>
public sealed class VaelmoorGame : Game
{
    private readonly GraphicsDeviceManager _graphics;

    public VaelmoorGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
        };

        Content.RootDirectory = "Content";
        IsMouseVisible = true;
    }

    protected override void Update(GameTime gameTime)
    {
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(18, 16, 22));

        base.Draw(gameTime);
    }
}
