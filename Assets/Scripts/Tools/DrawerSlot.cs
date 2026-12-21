using UnityEngine;

namespace HandsOffMyPlanet.Tools
{
    /// <summary>
    /// One cell of the floating tool drawer: its cell face lights up while a hand touches it.
    /// </summary>
    public class DrawerSlot : MonoBehaviour
    {
        [Tooltip("Hand, Shovel, Turret_1..Turret_4, Magnet, Bat. Empty = unused cell.")]
        public string itemId;

        [Tooltip("Face of the cell that is tinted when this slot is selected.")]
        public Renderer highlight;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        MaterialPropertyBlock _block;

        public bool IsEmpty => string.IsNullOrEmpty(itemId);

        public void SetSelected(bool selected)
        {
            if (!highlight) return;
            _block ??= new MaterialPropertyBlock();
            if (selected)
            {
                _block.SetColor(BaseColor, new Color(1f, 0.85f, 0.35f));
                highlight.SetPropertyBlock(_block);
            }
            else
            {
                highlight.SetPropertyBlock(null);
            }
        }
    }
}
