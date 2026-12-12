using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Core;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor;

/// <summary>
/// Root MonoGame application. Builds the world in the deterministic AGENTS.md order
/// (Input -> Movement -> Collision), spawns the test arena and draws it through <see cref="RenderSystem"/>.
/// </summary>
public sealed class VaelmoorGame : Game
{
    private const string WallTextureKey = "world/wall";
    private const string PlayerTextureKey = "player/vanguard";

    private const float PlayerSpeed = 180f;

    private const int PlayerColliderWidth = 28;
    private const int PlayerColliderHeight = 22;

    private const int ArenaWidth = 1600;
    private const int ArenaHeight = 1200;
    private const int WallThickness = 32;

    private static readonly Color _backgroundColor = new(18, 16, 22);
    private static readonly Color _wallTint = new(96, 90, 106);

    private readonly GraphicsDeviceManager _graphics;

    private World _world = null!;
    private InputService _input = null!;
    private Camera2D _camera = null!;
    private RenderSystem _renderer = null!;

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

    protected override void LoadContent()
    {
        _world = new World();
        _input = new InputService();
        _camera = new Camera2D(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

        CreateArena(_world.Entities);
        int player = CreatePlayer(_world.Entities, new Vector2(ArenaWidth * 0.5f, ArenaHeight * 0.5f));
        _camera.SnapTo(_world.Entities.GetPool<TransformComponent>().Get(player).Position);

        // Deterministic order: Input (polled in Update) -> Movement -> Collision.
        _world.AddSystem(new MovementSystem(_world.Entities, _input));
        _world.AddSystem(new CollisionSystem(_world.Entities));

        _renderer = new RenderSystem(_world.Entities, GraphicsDevice, _camera);

        base.LoadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        _input.Update();

        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _world.Update(dt);
        _renderer.Update(dt);

        base.Update(gameTime);
    }

    protected override void UnloadContent()
    {
        _renderer.Dispose();
        base.UnloadContent();
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(_backgroundColor);
        _renderer.Draw();

        base.Draw(gameTime);
    }

    private static int CreatePlayer(EntityManager entities, Vector2 position)
    {
        int player = entities.CreateEntity();

        entities.AddComponent(player, new TransformComponent(position));
        entities.AddComponent(player, new VelocityComponent(PlayerSpeed));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new ColliderComponent(
            new Rectangle(0, 0, PlayerColliderWidth, PlayerColliderHeight),
            new Vector2(-PlayerColliderWidth * 0.5f, -PlayerColliderHeight),
            isSolid: false));
        entities.AddComponent(player, new SpriteComponent(PlayerTextureKey, SpriteComponent.DefaultFrameSize, Color.White));
        entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));

        return player;
    }

    /// <summary>Builds the closed test arena: four border walls and two interior obstacles.</summary>
    private static void CreateArena(EntityManager entities)
    {
        AddWall(entities, ArenaWidth * 0.5f, WallThickness, ArenaWidth, WallThickness);
        AddWall(entities, ArenaWidth * 0.5f, ArenaHeight, ArenaWidth, WallThickness);
        AddWall(entities, WallThickness * 0.5f, ArenaHeight, WallThickness, ArenaHeight);
        AddWall(entities, ArenaWidth - (WallThickness * 0.5f), ArenaHeight, WallThickness, ArenaHeight);

        AddWall(entities, 520f, 500f, 180, 180);
        AddWall(entities, 1120f, 820f, 220, 120);
    }

    /// <summary>
    /// Adds a solid block whose transform sits at its bottom-center, the same anchor sprites use.
    /// <paramref name="bottomY"/> is the bottom edge, so a full-height side wall passes the arena height.
    /// </summary>
    private static void AddWall(EntityManager entities, float centerX, float bottomY, int width, int height)
    {
        int wall = entities.CreateEntity();

        entities.AddComponent(wall, new TransformComponent(new Vector2(centerX, bottomY)));
        entities.AddComponent(wall, new ColliderComponent(
            new Rectangle(0, 0, width, height),
            new Vector2(-width * 0.5f, -height),
            isSolid: true));
        entities.AddComponent(wall, new SpriteComponent(WallTextureKey, new Point(width, height), _wallTint));
    }
}
