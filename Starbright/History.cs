using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Starbright;

public partial class MainWindow
{
    List<Print>? historyTrail;
    Action? browseHistory, moreHistory, previousHistory;
    CancellationTokenSource? historyLoad;
    CancellationTokenSource? panelThumbnails;
    CancellationToken PanelThumbnails => (panelThumbnails??=new()).Token;
    readonly DispatcherTimer historyDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };
    EventHandler? refreshHistory;

    internal sealed class TileState
    {
        public Print? Entry;
        public CancellationTokenSource? Load;
        public Image Picture=null!;
        public TextBlock Caption=null!;
    }

    void CancelHistoryLoad()
    {
        historyDelay.Stop();
        previousHistory = moreHistory = browseHistory = null;
        historyLoad?.Cancel();
        historyLoad?.Dispose();
        historyLoad = null;
    }

    void EndHistory()
    {
        CancelHistoryLoad();
        repairSearch?.Cancel();
        panelThumbnails?.Cancel();
        panelThumbnails?.Dispose();
        panelThumbnails=null;
        if (refreshHistory != null) historyDelay.Tick -= refreshHistory;
        refreshHistory = null;
        Tiles.Children.Clear();
        Filters.Children.Clear();
    }

    void SetTrail(List<Print>? hits)
    {
        openedSave=null;
        historyTrail=hits;
        Prev.Visibility=Next.Visibility=(hits??session).Count>1?Visibility.Visible:Visibility.Collapsed;
        if(hits!=null)
        {
            Counter.Visibility=Visibility.Visible;
            Picture.ContextMenu=ArtworkMenu(preview);
            PositionText.Text=$"History   {hits.FindIndex(p=>p.File==preview?.File)+1} / {hits.Count}";
            if(preview?.Settings!=null)Info.Text+="   ·   Batch "+batchPosition;
            Info.ToolTip=Info.Text;
        }
    }
    string batchPosition="";
    void RecallHistory(Print p,List<Print> hits)
    {
        Recall(p.Recipe,p);
        SetTrail(hits);
    }
    void HistoryWheel(object sender, MouseWheelEventArgs e)
    {
        if(historyTrail==null || e.Delta==0)return;
        Cycle(e.Delta<0?1:-1);
        e.Handled=true;
    }
    void ToggleHistory(object sender, RoutedEventArgs e)
    {
        if (Shelf.IsVisible) { HideDrawer(sender,e); return; }
        HideDrawer(sender,e);
        var search = Field("", "Search prompts, models and collections");
        search.ToolTip = "Search prompts, models and collections";
        var stars = new ComboBox { ItemsSource = new[] { "All images", "★ Favorites", "Rated 4+", "Rated 5" }, SelectedIndex = 0, Width = 135, Margin = new(8,0,0,0) };
        var filter = new DockPanel { Margin = new(0,0,0,12) };
        DockPanel.SetDock(stars,Dock.Right);
        filter.Children.Add(stars);
        filter.Children.Add(search);
        Filters.Children.Add(Note("Search prompts, models, seeds and collections"));
        Filters.Children.Add(filter);
        System.Windows.Automation.AutomationProperties.SetName(stars,"Filter by rating");
        var summary=Note("");
        Filters.Children.Add(summary);
        Shelf.Visibility=Visibility.Visible;
        void Refresh()
        {
            CancelHistoryLoad();
            var token=(historyLoad=new CancellationTokenSource()).Token;
            var query=search.Text.Trim();
            int rating=stars.SelectedIndex;
            var marks=new Dictionary<string,Mark>(studio.Book.Marks);
            bool Matches(Print entry)
            {
                var mark=marks.GetValueOrDefault(entry.File);
                if(rating==1 && mark?.Favorite!=true || rating>=2 && (mark?.Rating??0)<rating+2)return false;
                if(query.Length==0)return true;
                var r=entry.Recipe;
                return $"{mark?.Collection} {r.Prompt} {r.Model} {ModelCatalog.Get(r.Model).Name} {r.Seed} {entry.File} {entry.Settings?.Parent}".Contains(query,StringComparison.OrdinalIgnoreCase);
            }
            var hits=new List<Print>();
            var reader=PrintStore.Records(gallery,token).Where(Matches).GetEnumerator();
            bool finished=false, opening=false;
            int shown=0;
            Task? reading=null;
            HistoryScroll.ScrollToHome();
            Tiles.Children.Clear();
            HistoryBrowse.IsEnabled=false;
            summary.Text="Looking for pictures…";
            // Fixed-size tiles are recycled: at most Cap hit tiles are realized at once, the oldest leave the
            // visual tree above the viewport and their thumbnail decodes are cancelled. Children[i] is hits[start+i].
            const int Cap=240, TileWidth=124, TileHeight=134;
            var pool=new List<Button>();
            int start=0;
            bool settling=false;
            Button BuildTile()
            {
                var card = new StackPanel();
                var picture = new Image { Width = TileWidth, Height = TileHeight, Stretch = Stretch.Uniform };
                card.Children.Add(picture);
                RenderOptions.SetBitmapScalingMode(card, BitmapScalingMode.HighQuality);
                var caption = new TextBlock { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 5, 0, 1) };
                card.Children.Add(caption);
                var button = new Button { Content = card, Margin = new(0, 0, 9, 10), Padding = new(4) };
                button.Tag = new TileState { Picture = picture, Caption = caption };
                button.Click += (_, _) => Guard(() => {
                    if(button.Tag is not TileState state)return;
                    if(state.Entry==null)Recall(original,null);else Open(state.Entry,false);
                });
                return button;
            }
            void BindTile(Button button, Print? entry, BitmapSource thumb, CancellationToken token)
            {
                var state=(TileState)button.Tag;
                state.Load?.Cancel();
                state.Load?.Dispose();
                state.Load=null;
                state.Entry=entry;
                state.Picture.ToolTip=null;
                state.Picture.Source = entry == null ? thumb : null;
                state.Caption.Text = entry == null ? "Example" : (GetMark(entry).Favorite ? "★ " : "") + entry.Created.ToString("MMM d  ·  HH:mm");
                if (entry != null)
                {
                    var load=CancellationTokenSource.CreateLinkedTokenSource(token);
                    state.Load=load;
                    _ = LoadThumb(state.Picture,entry.File,load.Token,TileWidth+8);
                }
                button.ToolTip = entry?.Recipe.Prompt ?? original.Prompt;
                System.Windows.Automation.AutomationProperties.SetName(button,entry==null?"Example":$"{entry.Recipe.Model}, seed {entry.Recipe.Seed}, {entry.Recipe.Prompt}");
                button.ContextMenu=ArtworkMenu(entry,entry==null?null:()=>Open(entry,true),entry==null);
            }
            void ReleaseTile(Button button)
            {
                if(button.Tag is TileState state)
                {
                    state.Load?.Cancel();
                    state.Load?.Dispose();
                    state.Load=null;
                    state.Entry=null;
                    state.Picture.Source=null;
                }
                button.ContextMenu=null;
                button.ToolTip=null;
                pool.Add(button);
            }
            Button Tile(Print? entry, BitmapSource thumb)
            {
                Button button;
                if (entry != null && pool.Count > 0)
                {
                    button=pool[^1];
                    pool.RemoveAt(pool.Count-1);
                }
                else button=BuildTile();
                BindTile(button,entry,thumb,token);
                Tiles.Children.Add(button);
                return button;
            }

            // Only one operation advances the cursor. Closing the drawer cancels
            // both a sparse search and thumbnail work already waiting for a slot.
            async Task ReadPage(bool all)
            {
                try
                {
                    var page=await Task.Run(()=>{
                        var result=new List<Print>();
                        while((all || result.Count<60) && reader.MoveNext())result.Add(reader.Current);
                        return result;
                    },token);
                    if(token.IsCancellationRequested)return;
                    hits.AddRange(page);
                    finished=all || page.Count<60;
                }
                finally
                {
                    if(finished || token.IsCancellationRequested)reader.Dispose();
                }
            }
            void Failed(Exception ex)
            {
                if(token.IsCancellationRequested)return;
                CancelHistoryLoad();
                summary.Text="Couldn’t read History. Reopen it to retry. "+ex.Message;
                HistoryBrowse.IsEnabled=false;
                Tiles.Children.Clear();
            }
            async void More()
            {
                if(opening || reading!=null || settling || token.IsCancellationRequested)return;
                try
                {
                    if(shown==hits.Count && !finished)
                    {
                        reading=ReadPage(false);
                        await reading;
                        reading=null;
                    }
                    if(token.IsCancellationRequested)return;
                    int limit=Math.Min(shown+60,hits.Count);
                    int page=limit-shown;
                    if(page>0 && shown-start+page>Cap)
                    {
                        int drop=shown-start+page-Cap;
                        var offset=HistoryScroll.VerticalOffset;
                        var extent=HistoryScroll.ExtentHeight;
                        settling=true;
                        try
                        {
                            for(int i=0;i<drop && Tiles.Children.Count>0;i++)
                            {
                                if(Tiles.Children[0] is Button old){Tiles.Children.RemoveAt(0);ReleaseTile(old);}
                                else Tiles.Children.RemoveAt(0);
                                start++;
                            }
                            Tiles.UpdateLayout();
                            HistoryScroll.UpdateLayout();
                            var removed=extent-HistoryScroll.ExtentHeight;
                            if(removed>0)HistoryScroll.ScrollToVerticalOffset(Math.Max(0,offset-removed));
                        }
                        finally{settling=false;}
                    }
                    while(shown<limit)Tile(hits[shown++],example);
                    bool sample=rating==0 && query.Length==0;
                    if(finished && shown==hits.Count)
                    {
                        moreHistory=null;
                        if(sample)Tile(null,example);
                    }
                    HistoryBrowse.IsEnabled=hits.Count>0 || sample;
                    summary.Text=hits.Count==0 ? (sample?"Your first painting will appear here.":"No matches. Try a shorter search or another rating.") :
                        $"{hits.Count} picture{(hits.Count==1?"":"s")}"+(finished?"":"  ·  Scroll for more");
                }
                catch(Exception ex){Failed(ex);}
            }
            async void Open(Print? entry,bool browse)
            {
                if(opening || token.IsCancellationRequested)return;
                opening=true;
                string message=summary.Text;
                try
                {
                    if(reading!=null)await reading;
                    if(token.IsCancellationRequested)return;
                    if(!finished)
                    {
                        summary.Text="Finding all matches…";
                        await ReadPage(true);
                        if(token.IsCancellationRequested)return;
                    }
                    Guard(()=>{
                        if(!browse)RecallHistory(entry!,hits);
                        else if(hits.Count>0)BrowsePrints(hits,entry??hits[0]);
                        else Viewer(example,"Example");
                    });
                }
                catch(Exception ex){Failed(ex);}
                finally
                {
                    opening=false;
                    if(!token.IsCancellationRequested)summary.Text=message;
                }
            }
            // Rehydrate the preceding page from known hits without rescanning the Gallery.
            previousHistory=()=>{
                if(start==0 || settling || opening || reading!=null || token.IsCancellationRequested)return;
                settling=true;
                try
                {
                    int count=start%60==0 ? 60 : start%60;
                    double offset=HistoryScroll.VerticalOffset;
                    while(Tiles.Children.Count>shown-start)Tiles.Children.RemoveAt(Tiles.Children.Count-1);
                    for(int i=0;i<count;i++)
                    {
                        var old=(Button)Tiles.Children[^1];
                        Tiles.Children.RemoveAt(Tiles.Children.Count-1);
                        ReleaseTile(old);
                        shown--;
                    }
                    HistoryScroll.UpdateLayout();
                    double extent=HistoryScroll.ExtentHeight;
                    for(int i=0;i<count;i++)
                    {
                        var button=pool[^1];
                        pool.RemoveAt(pool.Count-1);
                        BindTile(button,hits[--start],example,token);
                        Tiles.Children.Insert(0,button);
                    }
                    HistoryScroll.UpdateLayout();
                    HistoryScroll.ScrollToVerticalOffset(offset+HistoryScroll.ExtentHeight-extent);
                    moreHistory=More;
                }
                finally { settling=false; }
            };
            browseHistory=()=>Open(null,true);
            moreHistory=More;
            More();
        }
        refreshHistory=(_,_)=>Refresh();
        historyDelay.Tick+=refreshHistory;
        search.TextChanged+=(_,_)=>{
            CancelHistoryLoad();
            Tiles.Children.Clear();
            HistoryBrowse.IsEnabled=false;
            summary.Text="Searching…";
            historyDelay.Start();
        };
        stars.SelectionChanged+=(_,_)=>Refresh();
        Refresh();
    }

    readonly SemaphoreSlim decoders = new(2);
    async Task LoadThumb(Image target,string file,CancellationToken token,int width=180)
    {
        try
        {
            await decoders.WaitAsync(token);
            try
            {
                if(closing)return;
                var bitmap=await Task.Run(()=>Imaging.Read(Path.Combine(gallery,file),width),token);
                if(!token.IsCancellationRequested)target.Source=bitmap;
            }
            finally { decoders.Release(); }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception ex){if(!token.IsCancellationRequested)target.ToolTip=ex.Message;}
    }
}
