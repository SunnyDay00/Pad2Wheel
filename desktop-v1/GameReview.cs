using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace G7Pro;

internal sealed partial class MainWindow
{
    private bool ReviewChange(Window parent, GameProfile game, string file, bool restore)
    {
        var dialog = Dialog(restore ? "还原到指定快照" : "选择要修改的游戏输入", 748, 624);
        dialog.Owner = parent;
        var host = (Canvas)dialog.Content;
        var path = Text(file,14,colors.Muted);
        path.ToolTip = file;
        Add(host,path,24,63,700,52);
        var slots = LogicalOutput.Table(Map);
        var axes = slots.Take(3).Select(slot => new CheckBox
        {
            Content = slot.Label + "  " + Short(slot.Origin ?? "未分配",10),
            IsEnabled = slot.Assigned, IsChecked = slot.Assigned, Foreground = colors.Ink, ToolTip = slot.Display
        }).ToArray();
        var full = new CheckBox { Content="整套旧模板（含按键）", IsEnabled=slots.All(s => s.Assigned), Foreground=colors.Warm };
        var snapshots = new ComboBox { DisplayMemberPath = nameof(GameConfig.Backup.Label) };
        if (restore)
        {
            snapshots.ItemsSource = GameConfig.Backups(file,store.Root);
            Add(host,snapshots,24,120,700,37);
        }
        else
        {
            for(int i=0;i<3;i++) Add(host,axes[i],24+i*160,125,155,30);
            Add(host,full,509,125,215,30);
        }
        var help = Text("",14,colors.Warm);
        Add(host,help,24,165,700,58);
        var diff = new TextBox { IsReadOnly=true, TextWrapping=TextWrapping.NoWrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto, Background=colors.Recess, Foreground=colors.Ink,
            FontFamily = new FontFamily("Consolas"), FontSize=13, Padding = new Thickness(7) };
        Add(host,diff,24,225,700,284);
        var note = Text("仅修改上方文件。先退出游戏，等待云同步完成。每次操作前会另存本地快照。",13,colors.Muted);
        Add(host,note,24,519,700,46);
        GameConfig.Preview plan = null;
        bool saved = false;
        var apply = Action("确认写入上述变更",() =>
        {
            try
            {
                if (plan == null || engine.Busy) throw new InvalidOperationException("请先安全停止，再重新预览。");
                saved = GameConfig.Commit(plan);
                dialog.Close();
            }
            catch (Exception ex) { Set(note,ConfigError(ex),colors.Bad); }
        },true);
        Add(host,Action("取消",dialog.Close),393,565,119,40);
        Add(host,apply,526,565,198,40);
        void Refresh()
        {
            apply.IsEnabled = false;
            plan = null;
            diff.Text = "";
            if (restore && snapshots.SelectedItem == null)
            {
                help.Text = snapshots.Items.Count==0 ? "这个文件没有本地备份。" : "请选择要恢复的版本。";
                return;
            }
            bool replace = !restore && full.IsChecked == true;
            int mask = 0;
            for (int i=0;i<3;i++)
            {
                axes[i].IsEnabled = !replace && slots[i].Assigned;
                if (axes[i].IsChecked == true) mask |= 1 << i;
            }
            help.Text = restore ? "将还原整个文件，包括备份后自行修改的键位。请先对照下方差异。" :
                replace ? game.Id=="fh4" ? "这会替换自定义方向盘 1 的全部场景和键位。要保留自定义按键，请取消整套模板。" :
                    "这会修改油刹、转向、死区、反馈和手柄键位。要保留其他设定，请取消整套模板。" :
                "只修改勾选的轴。其他按键保持不变。整套模板需要三轴及 14 个按键都有来源。";
            if (!restore && !replace && mask==0) { help.Text="请勾选至少一条已分配轴。"; return; }
            try
            {
                plan = GameConfig.Prepare(game,file,store.Root,restore || replace ? 0 : mask, snapshots.SelectedItem as GameConfig.Backup);
                diff.Text = plan.Difference();
                diff.ScrollToHome();
                apply.IsEnabled = plan.Changed;
            }
            catch (Exception ex) { diff.Text=ConfigError(ex); }
        }
        foreach (var choice in axes.Append(full)) choice.Click += (_,_)=>Refresh();
        snapshots.SelectionChanged += (_,_)=>Refresh();
        Refresh();
        dialog.ShowDialog();
        return saved;
    }
}
