using BBI.Unity.Game;
using BepInEx.Configuration;
using UnityEngine;

namespace ShipbreakerVr;

// The thruster pack is a separate mesh fixed to the suit body, so looking round in real life
// brought it into view. Carry it round with the view to keep it on the player's back. It is a
// plain mesh with no collider or game logic.
internal sealed class VrThrusterPack : MonoBehaviour
{
    private const string PackName = "SM_Character_ThrusterPack_Cine";
    private static VrThrusterPack instance;
    private static ConfigEntry<bool> enabledSetting;
    private Transform pack;
    private Vector3 restPosition;
    private Quaternion restRotation;
    private bool moved;

    internal static void Configure(ConfigFile config) => enabledSetting = config.Bind("Body", "FollowsView", true,
        "Turn the player's thruster pack with the headset so it stays behind you when you turn in real life.");
    private void Awake() => instance = this;

    internal static void Register(GrabController player)
    {
        if (!instance || !player || (instance.pack && instance.pack.parent == player.transform)) return;
        var found = player.transform.Find(PackName);
        if (!found) return;
        instance.Restore();
        instance.pack = found;
        instance.restPosition = found.localPosition;
        instance.restRotation = found.localRotation;
    }

    private void LateUpdate()
    {
        if (!pack) return;
        var view = VrCamera.ViewCamera;
        if (!enabledSetting.Value || !view || !view.isActiveAndEnabled) { Restore(); return; }
        // The pack's parent sits at the body's eye point, so this swings the pack about the eyes.
        var head = view.transform.localRotation;
        pack.localPosition = head * restPosition;
        pack.localRotation = head * restRotation;
        moved = true;
    }

    private void Restore()
    {
        if (moved && pack) { pack.localPosition = restPosition; pack.localRotation = restRotation; }
        moved = false;
    }
    private void OnDisable() => Restore();
    private void OnDestroy() { if (instance == this) instance = null; }
}
