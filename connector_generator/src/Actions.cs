using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace ConnectorGenerator {
    internal sealed partial class MainForm {
        Form Dialog(string title,int width,int height) {
            return new Form {Text=title,BackColor=Card,ForeColor=White,StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,
                AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(width),S(height))};
        }
        ComboBox Choices(Control parent,string[] options,int x,int y,int width) {
            var box=Put(parent,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Bg,ForeColor=White,
                FlatStyle=FlatStyle.Flat},x,y,width,34);
            box.Items.AddRange(options);box.SelectedIndex=0;
            return box;
        }
        ListView Grid(Control parent,int x,int y,int w,int h,string[] headers,int[] widths) {
            var list=Put(parent,new ListView{BackColor=Bg,ForeColor=White,View=View.Details,FullRowSelect=true,
                HeaderStyle=ColumnHeaderStyle.Nonclickable,ShowItemToolTips=true,HideSelection=false,MultiSelect=false,
                BorderStyle=BorderStyle.None},x,y,w,h,13);
            for(int i=0;i<headers.Length;i++)list.Columns.Add(headers[i],S(widths[i]));
            return list;
        }
        void ShowProcesses() {
            var tree=recorder==null?lastTree:recorder.Tree;
            if(tree==null)return;
            using(var w=Dialog("进程视图 · 当前 Windows 会话",964,597))
            using(var tick=new Timer{Interval=850}) {
                var filter=Choices(w,new[]{"本轮新增","已关联","当前运行","全部记录"},24,27,148);
                filter.SelectedIndex=3;
                var text=Input(w,184,22,218,"按程序名或 PID 搜索");
                L(w,"按程序名或 PID 搜索",412,22,159,36,Gray,13);
                var stats=L(w,"",574,11,368,56,Gold,13);
                var list=Grid(w,24,74,916,393,new[]{"首次发现","程序","PID","父 PID","状态","关联","来源"},
                    new[]{102,268,74,74,115,120,137});
                L(w,"会话列表只保存在本机内存。报告仅收录观察目录内的进程、手动关联项及其新子进程。父 PID 只能说明进程关系。",24,469,912,47,Gray,13);
                var hint=L(w,recorder==null?"本轮录制已结束，关联项已写入报告。":"脚本可能由 cmd 或 PowerShell 执行。选择对应的进程，点“关联 / 取消”。",24,520,548,54,White,13);
                Action refresh=delegate {
                    if(w.IsDisposed)return;
                    var selected=list.SelectedItems.Count>0?(ProcessInfo)list.SelectedItems[0].Tag:null;
                    int top=list.TopItem==null?0:list.TopItem.Index;
                    var all=tree.Rows(false);
                    var rows=all.Where(x=>filter.SelectedIndex==0?!x.Baseline:filter.SelectedIndex==1?x.Relation!="仅本机":
                            filter.SelectedIndex==2?!x.EndMs.HasValue:true)
                        .Where(x=>text.Text.Length==0||x.Name.IndexOf(text.Text,StringComparison.OrdinalIgnoreCase)>=0||
                            x.Pid.ToString().Contains(text.Text)||x.ParentPid.ToString().Contains(text.Text)).Reverse().ToList();
                    stats.Text=tree.Mode+"  ·  "+rows.Count+" / "+all.Count;
                    list.BeginUpdate();
                    try {
                        list.Items.Clear();
                        foreach(var p in rows) {
                            var row=new ListViewItem(new[]{p.Baseline?"已在运行":Report.Time(p.StartMs),p.Name,p.Pid.ToString(),
                                p.ParentPid.ToString(),p.EndMs.HasValue?Report.Time(p.EndMs.Value)+" 退出":"可见",p.Relation,p.Source});
                            row.Tag=p;row.ToolTipText=p.Name;
                            if(p.Relation!="仅本机")row.ForeColor=Mint;
                            list.Items.Add(row);
                            if(selected!=null&&selected.Sequence==p.Sequence)row.Selected=true;
                        }
                    } finally {list.EndUpdate();}
                    if(top>0&&top<list.Items.Count)list.TopItem=list.Items[top];
                };
                var select=B(w,"关联 / 取消",593,526,178,44,delegate {
                    if(list.SelectedItems.Count==0){hint.Text="请先选择一行。";return;}
                    var p=(ProcessInfo)list.SelectedItems[0].Tag;
                    if(p.Scoped){hint.Text="此项已由程序路径确认。";return;}
                    tree.Select(p.Sequence,!p.Selected);
                    hint.Text=(p.Selected?"已取消手动关联 · ":"已关联 · ")+p.Name;
                    refresh();
                });
                select.Enabled=recorder!=null;
                B(w,"返回",787,526,153,44,w.Close);
                filter.SelectedIndexChanged+=delegate{refresh();};text.TextChanged+=delegate{refresh();};
                tick.Tick+=delegate{if(Control.MouseButtons==MouseButtons.None)refresh();};
                w.Shown+=delegate{refresh();tick.Start();};
                w.ShowDialog(this);
            }
        }
        void ShowGenerator() {
            if(String.IsNullOrWhiteSpace(plugin.Text)){Entry();if(String.IsNullOrWhiteSpace(plugin.Text))return;}
            using(var w=Dialog("生成 Connector  ·  复核与打包",1010,671)){
                var summary=L(w,"正在核对资源…",22,12,610,44,Gold,17,true);
                var sub=L(w,"",22,56,960,30,Gray,13);
                var files=Grid(w,22,91,966,219,new[]{"来源文件","根","目标 / 操作","依据"},new[]{247,70,315,302});
                var note=Put(w,new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                    BackColor=Bg,ForeColor=Gold,BorderStyle=BorderStyle.None},22,319,966,71,13);
                L(w,"插件 ID",22,397,370,24,Gray); L(w,"显示名称",403,397,375,24,Gray);
                L(w,"包版本",790,397,190,24,Gray);
                var id=Input(w,22,424,370,"插件 ID");
                var name=Input(w,403,424,375,"显示名称");
                var version=Input(w,790,424,198,"包版本");
                L(w,"未确定的根",22,467,142,25,Gray);L(w,"附加位置 ID",176,467,160,25,Gray);
                L(w,"附加位置名称",349,467,216,25,Gray);L(w,"目录标记（可选，用分号分隔）",585,467,399,25,Gray);
                var area=Choices(w,new[]{"请选择","游戏","附加"},22,498,142);
                var location=Input(w,176,495,162,"位置 ID");
                var label=Input(w,349,495,225,"位置名称");
                var markers=Input(w,585,495,403,"标记文件");
                var accept=Put(w,new CheckBox{Text="我已核对版本和目标，确认使用所选原包资源。整文件复制会覆盖目标内容。",ForeColor=White},22,539,960,34);
                var info=L(w,"",22,578,576,74,Gray,13);
                Builder plan=null;
                bool busy=false;
                string result=null;
                Button fromFile=null,clear=null,save=null;
                Action<bool> control=on=>{
                    busy=!on;fromFile.Enabled=clear.Enabled=save.Enabled=on;
                    files.Enabled=id.Enabled=name.Enabled=version.Enabled=accept.Enabled=on&&plan!=null;
                    area.Enabled=on&&plan!=null&&plan.Rows.Any(r=>r.Area=="待选");
                    location.Enabled=label.Enabled=markers.Enabled=on&&plan!=null&&plan.NeedsLocation;
                    save.Enabled=on&&plan!=null&&plan.Rows.Count!=0;
                };
                Action<Evidence,string> rebuild=async (data,filename)=>{
                    if(busy)return;
                    result=null;save.Text="生成适配包";files.Items.Clear();plan=null;note.Text="";
                    control(false);summary.Text="正在核对原包和报告…";
                    string input=plugin.Text;
                    try {
                        plan=await Task.Run(()=>new Builder(input,filename==null?data:Builder.ReadReport(filename)));
                        summary.Text=(plan.Session?"B2  ·  游戏创建后":plan.Declared?"A  ·  原包清单":"A  ·  录制匹配")+"    /    "+plan.Rows.Count+" 项";
                        sub.Text=filename!=null?"已载入 · "+filename:data!=null?"使用刚完成的录制。载入旧报告时请选择解压后的 evidence.json。":"仅分析原插件包。点击“载入报告”可对照先前的录制。";
                        id.Text=plan.DefaultId;name.Text=plan.DefaultName;version.Text=plan.DefaultVersion;
                        location.Text=plan.Corona?"corona":"extra-"+plan.DefaultId.Substring(0,Math.Min(54,plan.DefaultId.Length)).TrimEnd('-','.');
                        label.Text=plan.Corona?"日冕客户端根目录":"外部部署目录";
                        markers.Text=plan.Corona?"CoronaLauncher.exe;tools;CoronaData/Corona":"";
                        area.SelectedIndex=0;accept.Checked=false;
                        files.CheckBoxes=!plan.Declared;
                        foreach(var item in plan.Rows) {
                            var row=new ListViewItem(new[]{item.Source,item.Area,item.Target,item.Proof}){Tag=item,
                                Checked=plan.Declared||!item.Risk,ToolTipText=item.Source+" → "+item.Target+"\r\n"+item.Hash};
                            if(item.Risk)row.ForeColor=Coral;
                            files.Items.Add(row);
                        }
                        note.Text=String.Join(Environment.NewLine,plan.Notes);
                        info.Text="ZIP 含原资源，生成不会安装或运行插件。请在测试副本中验证。";
                    } catch(Exception e) {
                        summary.Text="需要更多证据";sub.Text="点击“载入报告”，选择已解压报告目录中的 evidence.json。";
                        note.Text=e.GetBaseException().Message;info.Text="缺少足够依据时不会创建适配包。";
                    }finally{control(true);}
                };
                fromFile=B(w,"载入报告",647,16,163,39,delegate {
                    using(var dialog=new OpenFileDialog{Title="载入旧报告，选择 evidence.json",Filter="观察证据|evidence.json|JSON|*.json"}){
                        if(dialog.ShowDialog(w)==DialogResult.OK)rebuild(null,dialog.FileName);
                    }
                });
                clear=B(w,"仅用原包",825,16,163,39,()=>rebuild(null,null));
                B(w,"关闭",613,593,136,46,()=>{if(!busy)w.Close();});
                save=B(w,"生成适配包",766,593,222,46,async ()=>{
                    if(busy||plan==null)return;
                    if(result!=null){try{Open(result);}catch(Exception e){info.Text=e.Message;}return;}
                    var chosen=files.Items.Cast<ListViewItem>().Where(i=>plan.Declared||i.Checked).Select(i=>(Mapping)i.Tag).ToArray();
                    if(!accept.Checked){info.Text="请先核对上方路径及版本，勾选确认。";return;}
                    var values=new[]{id.Text.Trim(),name.Text.Trim(),version.Text.Trim(),location.Text.Trim(),label.Text.Trim(),area.Text,markers.Text};
                    control(false);info.Text="复核摘要并打包中…";
                    try {
                        result=await Task.Run(()=>plan.Export(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Connectors"),
                            values[0],values[1],values[2],values[3],values[4],values[5],values[6],chosen,true));
                        save.Text="打开输出目录";info.Text="已生成 · "+result;message.Text="适配包已保存至 Connectors。请使用独立游戏副本测试。";
                    } catch(Exception e){info.Text=e.GetBaseException().Message;}
                    finally{control(true);}
                    if(result!=null)files.Enabled=id.Enabled=name.Enabled=version.Enabled=accept.Enabled=area.Enabled=location.Enabled=label.Enabled=markers.Enabled=false;
                });
                save.ForeColor=Gold;save.FlatAppearance.BorderColor=Gold;
                w.FormClosing+=(s,e)=>{e.Cancel=busy;};
                w.Shown+=delegate {rebuild(Scope.Eq.Equals(plugin.Text,lastPlugin)?lastEvidence:null,null);};
                w.ShowDialog(this);
            }
        }
    }
}
