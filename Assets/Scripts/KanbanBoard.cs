// The team's Kanban board, shown on the wall screen. Built at the start of Play from meeting_script.txt:
//   COLUMNS To decide | Weeks 1-2 | Week 3        the columns, left to right
//   CARD To decide: Login                          a card on the board at the start
//   BOARD Week 3: Lab result alerts | generic      during the meeting: add the card, or move it if a card
//                                                  with that title exists; the text after | is its note
// BOARD rows take no time. They follow IF-KIT, IF-NO-KIT, WITH-KIT and NO-KIT like any other row,
// so the board shows what this run decided. A changed card flashes for a moment.
// The room builder places this object on the wall screen and sets width and height (metres).

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class KanbanBoard : MonoBehaviour
{
    public MeetingScript script;
    [Tooltip("Board size in metres (set by the room builder to fit the screen).")]
    public float width = 1.4f, height = 0.8f;
    public string title = "EHR Patient Portal  |  Sprint plan";

    // Fewer pixels across the board = larger text. 1100 keeps card titles readable from the participant's seat.
    const float PixelWidth = 1100f;
    const float CardHeight = 125f, CardGap = 8f, Pad = 18f, TitleHeight = 60f, HeaderHeight = 50f;
    const float FlashSeconds = 2.5f;

    static readonly Color Background = new Color(0.11f, 0.13f, 0.17f);
    static readonly Color ColumnColor = new Color(0.17f, 0.2f, 0.25f);
    static readonly Color CardColor = new Color(0.96f, 0.95f, 0.91f);
    static readonly Color FlashColor = new Color(1f, 0.85f, 0.35f);
    static readonly Color Ink = new Color(0.12f, 0.12f, 0.14f);
    static readonly Color NoteInk = new Color(0.22f, 0.24f, 0.28f);

    class Card
    {
        public string title, note, column;
        public RectTransform rect;
        public Image image;
        public Text titleText, noteText;
        public float flashUntil;
    }

    readonly List<string> columns = new List<string>();
    readonly List<Card> cards = new List<Card>();
    readonly Dictionary<string, RectTransform> columnRects = new Dictionary<string, RectTransform>();
    RectTransform canvasRect;
    Font font;
    float pixelHeight, columnWidth;

    void Start() => ResetBoard();

    // Back to the starting cards (called at the start of every meeting run).
    public void ResetBoard()
    {
        if (script == null) return;
        if (canvasRect != null) Destroy(canvasRect.gameObject);
        cards.Clear();
        columns.Clear();
        columnRects.Clear();
        columns.AddRange(script.boardColumns);
        if (columns.Count == 0) { Debug.LogWarning("[Board] No COLUMNS row in meeting_script.txt."); return; }
        Build();
        foreach (var c in script.boardCards) Apply(c.column, c.text, c.note, false);
    }

    // Adds a card, or moves it (and changes its note) if a card with this title exists.
    // note null: keep the card's note.
    public void Apply(string column, string cardTitle, string note, bool flash = true)
    {
        if (canvasRect == null || string.IsNullOrEmpty(cardTitle)) return;
        if (!columnRects.ContainsKey(column))
        {
            Debug.LogWarning("[Board] No column \"" + column + "\". Columns: " + string.Join(", ", columns));
            return;
        }
        var card = cards.Find(c => string.Equals(c.title, cardTitle, System.StringComparison.OrdinalIgnoreCase));
        if (card == null) card = MakeCard(cardTitle);
        else cards.Remove(card);
        cards.Add(card);   // a new, moved or changed card goes to the bottom of its column
        card.column = column;
        if (note != null) card.note = note;
        card.noteText.text = card.note ?? "";
        if (flash) card.flashUntil = Time.time + FlashSeconds;
        Layout();
    }

    void Update()
    {
        foreach (var c in cards)
        {
            float left = c.flashUntil - Time.time;
            c.image.color = left > 0f ? Color.Lerp(CardColor, FlashColor, Mathf.Clamp01(left / 1f)) : CardColor;
        }
    }

    // ---------- building ----------
    void Build()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        pixelHeight = PixelWidth * height / Mathf.Max(width, 0.01f);

        var canvasGo = new GameObject("Board Canvas", typeof(RectTransform), typeof(Canvas));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvasRect = (RectTransform)canvasGo.transform;
        canvasRect.sizeDelta = new Vector2(PixelWidth, pixelHeight);
        canvasRect.localScale = Vector3.one * (width / PixelWidth);
        canvasRect.localPosition = Vector3.zero;
        canvasRect.localRotation = Quaternion.identity;

        Panel(canvasRect, "Background", Background, 0, 0, PixelWidth, pixelHeight);
        Label(canvasRect, title, 38, FontStyle.Bold, Color.white, Pad, Pad, PixelWidth - 2 * Pad, TitleHeight, TextAnchor.MiddleLeft);

        int n = columns.Count;
        columnWidth = (PixelWidth - Pad * (n + 1)) / n;
        float top = Pad + TitleHeight + Pad * 0.5f;
        for (int i = 0; i < n; i++)
        {
            float x = Pad + i * (columnWidth + Pad);
            var col = Panel(canvasRect, "Column " + columns[i], ColumnColor, x, top, columnWidth, pixelHeight - top - Pad);
            Label(col, columns[i], 30, FontStyle.Bold, new Color(0.85f, 0.88f, 0.95f), 16, 8, columnWidth - 32, HeaderHeight, TextAnchor.MiddleLeft);
            columnRects[columns[i]] = col;
        }
    }

    Card MakeCard(string cardTitle)
    {
        var card = new Card { title = cardTitle, note = "" };
        card.rect = Panel(canvasRect, "Card " + cardTitle, CardColor, 0, 0, columnWidth - 24, CardHeight);
        card.image = card.rect.GetComponent<Image>();
        // Title: up to two lines. Note: up to two lines below it.
        card.titleText = Label(card.rect, cardTitle, 24, FontStyle.Bold, Ink, 10, 6, columnWidth - 44, 58, TextAnchor.UpperLeft);
        card.noteText = Label(card.rect, "", 20, FontStyle.Normal, NoteInk, 10, 66, columnWidth - 44, CardHeight - 68, TextAnchor.UpperLeft);
        return card;
    }

    void Layout()
    {
        var count = new Dictionary<string, int>();
        foreach (var c in cards)
        {
            var col = columnRects[c.column];
            count.TryGetValue(c.column, out int k);
            count[c.column] = k + 1;
            c.rect.SetParent(col, false);
            Place(c.rect, 12, HeaderHeight + 8 + k * (CardHeight + CardGap), columnWidth - 24, CardHeight);
        }
    }

    // Rect from the parent's top-left corner, in board pixels.
    static void Place(RectTransform r, float x, float y, float w, float h)
    {
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = new Vector2(x, -y);
        r.sizeDelta = new Vector2(w, h);
        r.localScale = Vector3.one;
        r.localRotation = Quaternion.identity;
    }

    static RectTransform Panel(RectTransform parent, string name, Color color, float x, float y, float w, float h)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var r = (RectTransform)go.transform;
        r.SetParent(parent, false);
        Place(r, x, y, w, h);
        go.GetComponent<Image>().color = color;
        return r;
    }

    Text Label(RectTransform parent, string text, int size, FontStyle style, Color color, float x, float y, float w, float h, TextAnchor anchor)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        var r = (RectTransform)go.transform;
        r.SetParent(parent, false);
        Place(r, x, y, w, h);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = color;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        t.raycastTarget = false;
        return t;
    }
}
