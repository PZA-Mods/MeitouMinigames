// PZA's Minigames for Meitou: a panel's canvas in the panel's own units. Author: PZA. Licence: GPLv3 or later.
// Meitou hands a mod's panel its rectangle in screen pixels (the panel's size times the interface's scale) and takes rectangles in pixels,
// but text sizes in unscaled units. A layout in plain numbers only fits where the scale is 1 (1080p). Here everything is unscaled.
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace PZA.CatCrawlers.Scene;

readonly struct PanelCanvas(IMeitouCanvas ui)
{
    readonly float _s = ui.Scale is > 0.05f and < 20 ? ui.Scale : 1;

    /// <summary>The panel's body in unscaled units; <see cref="Px"/> takes every rectangle back.</summary>
    public UiRect Body(UiRect px) => new(px.X / _s, px.Y / _s, px.Width / _s, px.Height / _s);
    UiRect Px(UiRect r) => new(r.X * _s, r.Y * _s, r.Width * _s, r.Height * _s);

    public void Well(UiRect r) => ui.Well(Px(r));
    public void Text(string text, float x, float y, float size, Vector4? colour = null) => ui.Text(text, x * _s, y * _s, size, colour);
    public bool Button(string id, UiRect r, string label, bool selected = false, bool danger = false, bool disabled = false, string? tooltip = null) =>
        ui.Button(id, Px(r), label, selected: selected, danger: danger, disabled: disabled, tooltip: tooltip);
    public bool PaperButton(string id, UiRect r, string label, bool disabled = false) => ui.PaperButton(id, Px(r), label, disabled: disabled);
    public void ProgressBar(string id, UiRect r, float fraction) => ui.ProgressBar(id, Px(r), fraction);
}
