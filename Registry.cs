using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics;

namespace Dungeons2
{
    public class Registry
    {
        public static Registry Instance { get; } = new();

        public const int KeybagKeyWidth = 18, KeybagKeyHeight = 16;
        public const int MapKeyWidth = 24, MapKeyHeight = 24;
        public const int HighlightedKeyWidth = 29, HighlightedKeyHeight = 29;
        public const int SkillIconWidth = 29, SkillIconHeight = 29;
        public const int MapMarkerWidth = 15, MapMarkerHeight = 15;
        public const int WinterfaceMarkerWidth = 56, WinterfaceMarkerHeight = 10;
        public const int PlayerDotWidth = 9, PlayerDotHeight = 9;
        public static readonly PointInt32 RoomTickOffset = new(4, 18);
        public static readonly PointInt32[] PlayerDotOffsets = [new(7, 2), new(21, 2), new(14, 9), new(7, 16), new(21, 16)];

        public static readonly string[] Colors = ["o", "s", "y", "gr", "b", "p", "c", "go"];
        public static readonly string[] Shapes = ["t", "d", "r", "p", "co", "cr", "w", "s"];

        public readonly uint[][] MapKeys = new uint[64][];
        private readonly uint[][] _mapKeyTemplates = new uint[64][];
        public readonly uint[][] KeybagKeys = new uint[64][];
        public readonly uint[][] HighlightedKeys = new uint[64][];
        public readonly uint[][] RoomSignatures = new uint[16][];
        public readonly BitmapSource[] RoomBitmaps = new BitmapSource[16];
        public readonly BitmapSource[] CritRoomBitmaps = new BitmapSource[16];
        public readonly BitmapSource[] MysteryBitmaps = new BitmapSource[4];
        public readonly BitmapSource[] UnopenedBitmaps = new BitmapSource[4];

        public RawImage MapMarker { get; private set; } = new();

        public RawImage WinterfaceMarker { get; private set; } = new();
        public RawImage WinterfaceReady { get; private set; } = new();

        public readonly uint[][] PlayerDots = new uint[5][];
        public readonly BitmapSource[] PlayerDotBitmaps = new BitmapSource[5];
        public readonly Color[] PlayerDotColors = [Color.FromRgb(255, 96, 43), Color.FromRgb(0, 255, 247), Color.FromRgb(136, 247, 0), Color.FromRgb(251, 255, 133), Color.FromRgb(144, 176, 125)];
        public readonly SolidColorBrush[] PlayerDotBrushes;

        public RawImage HudMarker { get; private set; } = new();
        public BitmapSource? BaseOverlayBitmap { get; private set; }
        public BitmapSource? BossOverlayBitmap { get; private set; }

        private readonly (string, int)[] skillDoorData = [
            ("Crafting", 2),
            ("Runecrafting", 4),
            ("Smithing", 4),
            ("Woodcutting", 4),
            ("Prayer", 5),
            ("Mining", 6),
            ("Magic", 7),
            ("Firemaking", 8),
            ("Strength", 8),
            ("Construction", 2),
            ("Herblore", 3),
            ("Invention", 3),
            ("Thieving", 3),
            ("Summoning", 4),
            ("Archaeology", 5),
            ("Farming", 5),
            ("Divination", 5),
            ("Agility", 7),
        ];

        public readonly SkillDoor[] SkillDoors;

        private bool _isInitialized;
        private readonly Lock _initLock = new();

        private Registry()
        {
            SkillDoors = new SkillDoor[skillDoorData.Length];
            PlayerDotBrushes = new SolidColorBrush[5];
            for (int i = 0; i < 5; ++i)
                PlayerDotBrushes[i] = new SolidColorBrush(PlayerDotColors[i]) { Opacity = 0.5 };
        }

        public void Initialize()
        {
            lock (_initLock)
            {
                if (_isInitialized) return;

                // Exported key sheets use color rows and shape columns, matching GetKeyName.
                SpriteLoader.LoadSpriteSheet("Dungeons2.Images.keybag_keys.png", 8, 8, KeybagKeyWidth, KeybagKeyHeight).CopyTo(KeybagKeys, 0);
                SpriteLoader.LoadSpriteSheet("Dungeons2.Images.map_keys.png", 8, 8, MapKeyWidth, MapKeyHeight).CopyTo(MapKeys, 0);
                // The wedge's bottom edge varies between renders. Mask it only for matching.
                MapKeys.CopyTo(_mapKeyTemplates, 0);
                for (int i = 0; i < MapKeys.Length; ++i)
                {
                    if (Shapes[i % Shapes.Length] != "w") continue;
                    _mapKeyTemplates[i] = (uint[])MapKeys[i].Clone();
                    Array.Clear(_mapKeyTemplates[i], 18 * MapKeyWidth, MapKeyWidth);
                }
                SpriteLoader.LoadSpriteSheet("Dungeons2.Images.highlighted_keys.png", 8, 8, HighlightedKeyWidth, HighlightedKeyHeight).CopyTo(HighlightedKeys, 0);

                uint[][] rooms = SpriteLoader.LoadSpriteSheet("Dungeons2.Images.rooms.png", 1, 16, 32, 32);
                for (int i = 0; i < 16; ++i)
                {
                    var bitmap = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, rooms[i], 32 * 4);
                    bitmap.Freeze();
                    RoomBitmaps[i] = bitmap;
                    RoomSignatures[i] = ComputeSignature(new(rooms[i], 32, 32));
                }

                uint[][] crit = SpriteLoader.LoadSpriteSheet("Dungeons2.Images.critical_rooms.png", 1, 16, 32, 32);
                for (int i = 0; i < 16; ++i)
                {
                    var bitmap = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, crit[i], 32 * 4);
                    bitmap.Freeze();
                    CritRoomBitmaps[i] = bitmap;
                }

                uint[][] mystery = SpriteLoader.LoadSpriteSheet("Dungeons2.Images.mystery.png", 1, 4, 32, 32);
                for (int i = 0; i < 4; ++i)
                {
                    var bitmap = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, mystery[i], 32 * 4);
                    bitmap.Freeze();
                    MysteryBitmaps[i] = bitmap;
                }

                uint[][] unopened = SpriteLoader.LoadSpriteSheet("Dungeons2.Images.unopened.png", 1, 4, 32, 32);
                for (int i = 0; i < 4; ++i)
                {
                    var bitmap = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, unopened[i], 32 * 4);
                    bitmap.Freeze();
                    UnopenedBitmaps[i] = bitmap;
                }

                MapMarker = SpriteLoader.LoadSprite("Dungeons2.Images.map_marker.png");
                WinterfaceMarker = SpriteLoader.LoadSprite("Dungeons2.Images.winterface_marker.png");
                WinterfaceReady = SpriteLoader.LoadSprite("Dungeons2.Images.winterface_ready.png");
                HudMarker = SpriteLoader.LoadSprite("Dungeons2.Images.hud_marker.png");

                SpriteLoader.LoadSpriteSheet("Dungeons2.Images.player_dots.png", 1, 5, PlayerDotWidth, PlayerDotHeight).CopyTo(PlayerDots, 0);
                for (int i = 0; i < PlayerDots.Length; ++i)
                {
                    var bitmap = BitmapSource.Create(PlayerDotWidth, PlayerDotHeight, 96, 96, PixelFormats.Bgra32, null, PlayerDots[i], PlayerDotWidth * 4);
                    bitmap.Freeze();
                    PlayerDotBitmaps[i] = bitmap;
                }
                uint[][] skillIcons = SpriteLoader.LoadSpriteSheet("Dungeons2.Images.skills.png", 1, SkillDoors.Length, SkillIconWidth, SkillIconHeight);
                for (int i = 0; i < skillDoorData.Length; ++i)
                {
                    SkillDoors[i] = new(skillDoorData[i].Item1, skillDoorData[i].Item2, new(skillIcons[i], SkillIconWidth, SkillIconHeight));
                }

                var baseOverlay = SpriteLoader.LoadSprite("Dungeons2.Images.base_overlay.png");
                BaseOverlayBitmap = BitmapSource.Create(baseOverlay.Width, baseOverlay.Height, 96, 96, PixelFormats.Bgra32, null, baseOverlay.Pixels, baseOverlay.Width * 4);
                var bossOverlay = SpriteLoader.LoadSprite("Dungeons2.Images.boss_overlay.png");
                BossOverlayBitmap = BitmapSource.Create(bossOverlay.Width, bossOverlay.Height, 96, 96, PixelFormats.Bgra32, null, bossOverlay.Pixels, bossOverlay.Width * 4);

                _isInitialized = true;
            }
        }

        public RawImageView GetKeybagKey(int index) => new(KeybagKeys[index], KeybagKeyWidth, KeybagKeyHeight);

        public RawImageView GetMapKey(int index) => new(MapKeys[index], MapKeyWidth, MapKeyHeight);

        public RawImageView GetMapKeyTemplate(int index) => new(_mapKeyTemplates[index], MapKeyWidth, MapKeyHeight);

        public RawImageView GetHighlightedMapKey(int index) => new(HighlightedKeys[index], HighlightedKeyWidth, HighlightedKeyHeight);

        public RawImage GetSkillIcon(int index) => SkillDoors[index].Image;

        public RawImageView GetPlayerDot(int index) => new(PlayerDots[index], PlayerDotWidth, PlayerDotHeight);

        public static string GetKeyName(int index) => index < 0 ? "none" : Colors[index / 8] + Shapes[index % 8];

        public static uint[] ComputeSignature(RawImageView image, int offX = 0, int offY = 0)
        {
            return
            [
                image[offX + 6, offY + 7],
                image[offX + 7, offY + 7],
                image[offX + 6, offY + 8],
                image[offX + 7, offY + 8]
            ];
        }

        public static SolidColorBrush GetTicksBrush(int ticks) => ticks <= 10 ? Brushes.Lime : ticks <= 20 ? Brushes.Yellow : Brushes.Red;
    }
}
