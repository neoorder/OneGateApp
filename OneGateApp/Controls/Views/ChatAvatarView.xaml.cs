using NeoOrder.OneGate.Services.Messaging;
using System.Globalization;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;

namespace NeoOrder.OneGate.Controls.Views;

public partial class ChatAvatarView : Border
{
    public static readonly BindableProperty AddressProperty = BindableProperty.Create(nameof(Address), typeof(string), typeof(ChatAvatarView), null, propertyChanged: Changed);
    public static readonly BindableProperty DisplayNameProperty = BindableProperty.Create(nameof(DisplayName), typeof(string), typeof(ChatAvatarView), null, propertyChanged: Changed);
    public static readonly BindableProperty IsSelfProperty = BindableProperty.Create(nameof(IsSelf), typeof(bool), typeof(ChatAvatarView), false, propertyChanged: Changed);
    public string? Address { get => (string?)GetValue(AddressProperty); set => SetValue(AddressProperty, value); }
    public string? DisplayName { get => (string?)GetValue(DisplayNameProperty); set => SetValue(DisplayNameProperty, value); }
    public bool IsSelf { get => (bool)GetValue(IsSelfProperty); set => SetValue(IsSelfProperty, value); }
    MessagingService? messaging;
    ChatAvatarService? images;
    Page? page;
    IDispatcherTimer? timer;
    CancellationTokenSource? imageLoad;
    string? identity;
    string? imageKey;
    bool loaded;
    readonly List<VisualElement> visibilityParents = [];
    readonly List<ScrollView> scrollParents = [];

    public ChatAvatarView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) =>
        {
            Initial.FontSize = Math.Max(14, Width * .4);
            DefaultIcon.WidthRequest = DefaultIcon.HeightRequest = Math.Min(Width, Height) * .6;
            Refresh();
        };
    }

    static void Changed(BindableObject sender, object oldValue, object newValue) => ((ChatAvatarView)sender).Refresh();

    void OnLoaded(object? sender, EventArgs e)
    {
        if (loaded) return;
        loaded = true;
        messaging = Handler?.MauiContext?.Services.GetService<MessagingService>();
        images = Handler?.MauiContext?.Services.GetService<ChatAvatarService>();
        if (messaging is not null)
        {
            messaging.ChatProfilesChanged += OnProfilesChanged;
            messaging.Changed += OnMessagingChanged;
        }
        for (Element? parent = Parent; parent is not null; parent = parent.Parent)
            if (parent is Page ancestor) { page = ancestor; break; }
        if (page is not null)
        {
            page.Appearing += OnAppearing;
            page.Disappearing += OnDisappearing;
        }
        for (Element? parent = this; parent is not null; parent = parent.Parent)
            if (parent is VisualElement visual)
            {
                visibilityParents.Add(visual);
                visual.PropertyChanged += OnVisibilityChanged;
                if (visual is ScrollView scroll) { scrollParents.Add(scroll); scroll.Scrolled += OnScrolled; }
            }
        timer = Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMinutes(5);
        timer.Tick += OnProfilesChanged;
        timer.Start();
        Refresh();
    }

    void OnUnloaded(object? sender, EventArgs e)
    {
        loaded = false;
        timer?.Stop();
        if (timer is not null) timer.Tick -= OnProfilesChanged;
        timer = null;
        if (messaging is not null)
        {
            messaging.ChatProfilesChanged -= OnProfilesChanged;
            messaging.Changed -= OnMessagingChanged;
        }
        if (page is not null) { page.Appearing -= OnAppearing; page.Disappearing -= OnDisappearing; }
        page = null;
        foreach (var parent in visibilityParents) parent.PropertyChanged -= OnVisibilityChanged;
        visibilityParents.Clear();
        foreach (var scroll in scrollParents) scroll.Scrolled -= OnScrolled;
        scrollParents.Clear();
        ResetImage();
        identity = null;
    }

    void OnAppearing(object? sender, EventArgs e) { timer?.Start(); Refresh(force: true); }
    void OnDisappearing(object? sender, EventArgs e) { timer?.Stop(); ResetImage(); }
    void OnVisibilityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IsVisible)) return;
        if (!IsShown()) ResetImage();
        else Refresh(force: true);
    }
    void OnScrolled(object? sender, ScrolledEventArgs e)
    {
        if (IsShown()) Refresh();
        else ResetImage();
    }
    void OnProfilesChanged(object? sender, EventArgs e) => Refresh();
    void OnMessagingChanged(object? sender, MessagingChangedEventArgs e) => Refresh();

    bool IsShown()
    {
        if (!loaded || !(timer?.IsRunning ?? false) || Width <= 0 || Height <= 0) return false;
        double x = 0, y = 0;
        for (Element? current = this; current is not null; current = current.Parent)
        {
            if (current is not VisualElement visual) continue;
            if (!visual.IsVisible) return false;
            if (visual is ScrollView scroll)
            {
                x -= scroll.ScrollX; y -= scroll.ScrollY;
                if (x + Width <= 0 || y + Height <= 0 || x >= scroll.Width || y >= scroll.Height) return false;
            }
            x += visual.X; y += visual.Y;
        }
        return true;
    }

    void Refresh(bool force = false)
    {
        if (Initial is null) return;
        string? name = DisplayName;
        string? account = messaging?.AccountId;
        string? address = IsSelf ? messaging?.Address : Address?.Split(':').Last();
        string key = account + "\n" + address;
        if (identity != key)
        {
            identity = key;
            Pattern.Drawable = string.IsNullOrWhiteSpace(address) ? null : new AvatarPattern(address);
            ResetImage();
        }
        var profile = account is not null && address is not null ? messaging?.GetChatDisplayProfile(account, address) : null;
        name = string.IsNullOrWhiteSpace(name) ? profile?.Nickname : name;
        Initial.Text = string.IsNullOrWhiteSpace(name) ? null : StringInfo.GetNextTextElement(name).ToUpperInvariant();
        UpdateFallback();
        if (!IsShown() || messaging?.IsEnabled != true || account is null || string.IsNullOrEmpty(address)) return;
        _ = messaging.RefreshChatDisplayProfileAsync(account, address, force);
        var reference = profile?.Avatar;
        string? next = reference?.ToJson();
        if (next == imageKey) return;
        ResetImage();
        imageKey = next;
        if (reference is null || images is null) return;
        var cancellation = new CancellationTokenSource();
        imageLoad = cancellation;
        _ = LoadImageAsync(reference, key, cancellation);
    }

    async Task LoadImageAsync(Meshline.Models.Protocol.ContentReference reference, string key, CancellationTokenSource cancellation)
    {
        try
        {
            string? path = await images!.GetImageAsync(reference, cancellation.Token);
            if (cancellation.IsCancellationRequested || identity != key || !ReferenceEquals(imageLoad, cancellation) || !IsShown()) return;
            AvatarImage.Source = path;
            AvatarImage.IsVisible = path is not null;
            UpdateFallback();
            if (path is null) imageKey = null; // Retry on later demand, subject to the shared cooldown.
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(imageLoad, cancellation)) imageLoad = null;
            cancellation.Dispose();
        }
    }

    void ResetImage()
    {
        imageLoad?.Cancel();
        imageLoad = null;
        imageKey = null;
        if (AvatarImage is not null)
        {
            AvatarImage.Source = null; AvatarImage.IsVisible = false;
            UpdateFallback();
        }
    }

    void UpdateFallback()
    {
        bool visible = !AvatarImage.IsVisible;
        Pattern.IsVisible = visible && Pattern.Drawable is not null;
        Initial.IsVisible = visible && Pattern.Drawable is null && Initial.Text is not null;
        DefaultIcon.IsVisible = visible && Pattern.Drawable is null && Initial.Text is null;
    }

    // Use the address alone so the same person keeps their pattern across views and nickname changes.
    sealed class AvatarPattern(string address) : IDrawable
    {
        readonly byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(address));

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            float hue = hash[0] / 256f;
            canvas.FillColor = Color.FromHsla(hue, .65f, .91f);
            canvas.FillRectangle(dirtyRect);
            var primary = Color.FromHsla(hue, .65f, .34f);
            // Keep the second hue at least a quarter turn away from the first.
            var accent = Color.FromHsla((hue + .25f + hash[6] / 512f) % 1, .75f, .28f);
            int accentRow = hash[7] % 4;
            float cell = Math.Min(dirtyRect.Width, dirtyRect.Height) / 7;
            for (int y = 0; y < 5; y++)
            {
                canvas.FillColor = y == accentRow || y == accentRow + 1 ? accent : primary;
                int row = 1 + hash[y + 1] % 7;
                for (int x = 0; x < 5; x++)
                    if ((row & (1 << Math.Min(x, 4 - x))) != 0)
                        canvas.FillRoundedRectangle((x + 1) * cell, (y + 1) * cell, cell, cell, cell * .2f);
            }
        }
    }
}
