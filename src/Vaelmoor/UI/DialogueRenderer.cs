using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>
/// Draws the active <see cref="DialogueOverlay"/> conversation (T14.3): NPC name, wrapped dialogue text, objective
/// progress, branch choices, action options and the control hint. It owns its <see cref="SpriteBatch"/> and draws with
/// the shared built-in bitmap font of <see cref="HudRenderer"/>, so no font asset is needed.
/// </summary>
public sealed class DialogueRenderer : IDisposable
{
    private const int BorderThickness = 2;
    private static readonly int _panelWidth = HudRenderer.ScaleUi(680);
    private static readonly int _panelPadding = HudRenderer.ScaleUi(14);

    private static readonly Color _panelColor = new(12, 10, 18, 238);
    private static readonly Color _panelBorderColor = new(120, 112, 136);
    private static readonly Color _selectionColor = new(64, 56, 84, 230);
    private static readonly Color _labelColor = new(226, 222, 232);
    private static readonly Color _titleColor = new(238, 214, 158);
    private static readonly Color _hintColor = new(160, 156, 170);

    private readonly DialogueOverlay _dialogue;
    private readonly ComponentPool<PlayerTagComponent> _players;
    private readonly ComponentPool<PlayerProfileComponent> _profiles;
    private readonly GraphicsDevice? _graphicsDevice;
    private readonly ViewportManager? _viewportManager;
    private readonly LocalizationService _localization;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;

    private string _cachedNpcNameKey = string.Empty;
    private string _cachedTextKey = string.Empty;
    private string _cachedPromptKey = string.Empty;
    private string _cachedLanguage = string.Empty;
    private string _cachedPlayerName = string.Empty;
    private CharacterGender _cachedGender;
    private string _nameLabel = string.Empty;
    private string _hintLabel = string.Empty;
    private string[] _textLines = Array.Empty<string>();
    private string[] _promptLines = Array.Empty<string>();

    public DialogueRenderer(
        DialogueOverlay dialogue,
        EntityManager entities,
        GraphicsDevice graphicsDevice,
        LocalizationService localization,
        ViewportManager? viewportManager = null)
    {
        ArgumentNullException.ThrowIfNull(dialogue);
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(graphicsDevice);
        ArgumentNullException.ThrowIfNull(localization);

        _dialogue = dialogue;
        _players = entities.GetPool<PlayerTagComponent>();
        _profiles = entities.GetPool<PlayerProfileComponent>();
        _graphicsDevice = graphicsDevice;
        _viewportManager = viewportManager;
        _localization = localization;
        _spriteBatch = new SpriteBatch(graphicsDevice);
        _pixel = new Texture2D(graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
        _hintLabel = _localization.Get("dialogue.hint");
        _localization.Changed += OnLocalizationChanged;
    }

    /// <summary>Draws the active dialogue; a no-op while no conversation is open.</summary>
    public void Draw()
    {
        if (!_dialogue.IsVisible || _spriteBatch is null || _pixel is null || _graphicsDevice is null)
        {
            return;
        }

        string playerName = string.Empty;
        CharacterGender gender = CharacterGender.Male;
        ReadOnlySpan<int> players = _players.Entities;

        if (players.Length > 0 && _profiles.TryGet(players[0], out PlayerProfileComponent profile))
        {
            playerName = profile.PlayerName ?? string.Empty;
            gender = profile.Gender;
        }

        RefreshCachedLines(playerName, gender);

        int optionCount = _dialogue.Kind == DialogueKind.BranchChoice
            ? _dialogue.Choices.Count + _dialogue.Options.Count
            : _dialogue.Options.Count;
        bool hasObjective = _dialogue.Kind == DialogueKind.InProgress && _dialogue.ObjectiveRequired > 0;
        int lineHeight = HudRenderer.LineHeight;
        int rows = 1 + _textLines.Length + _promptLines.Length + (hasObjective ? 1 : 0) + 1;

        if (optionCount > 0)
        {
            rows += optionCount + 1;
        }

        int panelHeight = (_panelPadding * 2) + (rows * lineHeight);
        float scale;
        Point viewport;

        if (_viewportManager is not null)
        {
            scale = _viewportManager.UiScaleMultiplier;
            viewport = _viewportManager.UiLayoutSize;
        }
        else
        {
            Viewport current = _graphicsDevice.Viewport;
            scale = HudRenderer.GetViewportScale(current.Width, current.Height);
            viewport = HudRenderer.GetVirtualViewportSize(current.Width, current.Height);
        }

        Matrix transform = scale == 1f ? Matrix.Identity : Matrix.CreateScale(scale, scale, 1f);
        Rectangle panel = HudRenderer.AnchorCenter(viewport.X, viewport.Y, _panelWidth, panelHeight);
        int x = panel.X + _panelPadding;
        int y = panel.Y + _panelPadding;
        int contentWidth = _panelWidth - (_panelPadding * 2);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        _spriteBatch.Draw(_pixel, panel, _panelColor);
        DrawBorder(panel);

        HudRenderer.DrawOverlayText(_spriteBatch, _pixel, _nameLabel, x, y, _titleColor);
        y += lineHeight;

        for (int i = 0; i < _textLines.Length; i++)
        {
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, _textLines[i], x, y, _labelColor);
            y += lineHeight;
        }

        for (int i = 0; i < _promptLines.Length; i++)
        {
            HudRenderer.DrawOverlayText(_spriteBatch, _pixel, _promptLines[i], x, y, _titleColor);
            y += lineHeight;
        }

        if (hasObjective)
        {
            int objectiveX = HudRenderer.DrawOverlayText(
                _spriteBatch,
                _pixel,
                _localization.Get("hud.quest.objective"),
                x,
                y,
                _hintColor);
            string targetKey = HudRenderer.GetObjectiveTargetKey(_dialogue.ObjectiveTargetId);
            string targetLabel = targetKey.Length > 0
                ? _localization.Get(targetKey)
                : _dialogue.ObjectiveTargetId;
            objectiveX = HudRenderer.DrawOverlayText(_spriteBatch, _pixel, targetLabel, objectiveX + HudRenderer.ScaleUi(4), y, _labelColor);
            objectiveX = HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, _dialogue.ObjectiveCurrent, objectiveX + HudRenderer.ScaleUi(6), y, _labelColor);
            objectiveX = HudRenderer.DrawOverlayText(_spriteBatch, _pixel, "/", objectiveX + HudRenderer.ScaleUi(3), y, _hintColor);
            HudRenderer.DrawOverlayNumber(_spriteBatch, _pixel, _dialogue.ObjectiveRequired, objectiveX + HudRenderer.ScaleUi(3), y, _labelColor);
            y += lineHeight;
        }

        if (optionCount > 0)
        {
            y += lineHeight;

            for (int i = 0; i < optionCount; i++)
            {
                if (i == _dialogue.SelectedIndex)
                {
                    _spriteBatch.Draw(
                        _pixel,
                        new Rectangle(x - HudRenderer.ScaleUi(2), y - HudRenderer.ScaleUi(1), contentWidth + HudRenderer.ScaleUi(4), lineHeight),
                        _selectionColor);
                }

                string label = ResolveOptionLabel(i, playerName, gender);
                HudRenderer.DrawOverlayText(_spriteBatch, _pixel, label, x, y, i == _dialogue.SelectedIndex ? _titleColor : _labelColor);
                y += lineHeight;
            }
        }

        HudRenderer.DrawOverlayText(_spriteBatch, _pixel, _hintLabel, x, y, _hintColor);
        _spriteBatch.End();
    }

    private string ResolveOptionLabel(int index, string playerName, CharacterGender gender)
    {
        if (_dialogue.Kind == DialogueKind.BranchChoice)
        {
            if (index < _dialogue.Choices.Count)
            {
                return _localization.FormatForPlayer(_dialogue.Choices[index].TitleKey, playerName, gender);
            }

            index -= _dialogue.Choices.Count;
        }

        return index >= 0 && index < _dialogue.Options.Count
            ? _localization.FormatForPlayer(_dialogue.Options[index].LabelKey, playerName, gender)
            : string.Empty;
    }

    private void RefreshCachedLines(string playerName, CharacterGender gender)
    {
        if (string.Equals(_cachedNpcNameKey, _dialogue.NpcNameKey, StringComparison.Ordinal)
            && string.Equals(_cachedTextKey, _dialogue.TextKey, StringComparison.Ordinal)
            && string.Equals(_cachedPromptKey, _dialogue.PromptKey, StringComparison.Ordinal)
            && string.Equals(_cachedLanguage, _localization.Language, StringComparison.Ordinal)
            && string.Equals(_cachedPlayerName, playerName, StringComparison.Ordinal)
            && _cachedGender == gender)
        {
            return;
        }

        _cachedNpcNameKey = _dialogue.NpcNameKey;
        _cachedTextKey = _dialogue.TextKey;
        _cachedPromptKey = _dialogue.PromptKey;
        _cachedLanguage = _localization.Language;
        _cachedPlayerName = playerName;
        _cachedGender = gender;

        _nameLabel = string.IsNullOrWhiteSpace(_dialogue.NpcNameKey)
            ? string.Empty
            : _localization.FormatForPlayer(_dialogue.NpcNameKey, playerName, gender);
        _textLines = WrapLines(
            string.IsNullOrWhiteSpace(_dialogue.TextKey)
                ? string.Empty
                : _localization.FormatForPlayer(_dialogue.TextKey, playerName, gender));
        _promptLines = WrapLines(
            string.IsNullOrWhiteSpace(_dialogue.PromptKey)
                ? string.Empty
                : _localization.FormatForPlayer(_dialogue.PromptKey, playerName, gender));
    }

    private static string[] WrapLines(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        int maxChars = Math.Max((_panelWidth - (_panelPadding * 2)) / HudRenderer.GlyphAdvance, 8);
        List<string> lines = new();
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string current = string.Empty;

        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];

            if (current.Length == 0)
            {
                current = word;
            }
            else if (current.Length + 1 + word.Length <= maxChars)
            {
                current += " " + word;
            }
            else
            {
                lines.Add(current);
                current = word;
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        return lines.ToArray();
    }

    private void DrawBorder(Rectangle box)
    {
        _spriteBatch!.Draw(_pixel!, new Rectangle(box.Left, box.Top, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Bottom - BorderThickness, box.Width, BorderThickness), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Left, box.Top, BorderThickness, box.Height), _panelBorderColor);
        _spriteBatch.Draw(_pixel!, new Rectangle(box.Right - BorderThickness, box.Top, BorderThickness, box.Height), _panelBorderColor);
    }

    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        _hintLabel = _localization.Get("dialogue.hint");
    }

    public void Dispose()
    {
        _localization.Changed -= OnLocalizationChanged;
        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }
}
