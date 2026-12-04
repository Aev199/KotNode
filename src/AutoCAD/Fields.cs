using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

namespace KotNode.AutoCAD
{
    sealed class Fields : Form
    {
        readonly TableLayoutPanel table=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,Padding=new Padding(8)};
        readonly System.Collections.Generic.Dictionary<string,Control> inputs=new System.Collections.Generic.Dictionary<string,Control>();
        public Action ValidateFields;
        internal Action<Exception> ValidationFailed;
        public Fields(string title)
        {
            Text=title;Width=610;Height=660;AutoScroll=true;StartPosition=FormStartPosition.CenterScreen;MinimizeBox=false;MaximizeBox=false;
            var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};var ok=new Button{Text="Применить",AutoSize=true};var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel};ok.Click+=(s,e)=>{try{ValidateFields?.Invoke();DialogResult=DialogResult.OK;Close();}catch(Exception ex){if(ValidationFailed!=null)ValidationFailed(ex);else MessageBox.Show(ex.Message,"Параметры");}};buttons.Controls.Add(ok);buttons.Controls.Add(cancel);Controls.Add(table);Controls.Add(buttons);AcceptButton=ok;CancelButton=cancel;KnotTheme.Surface(this);KnotTheme.Primary(ok);
        }
        void Add(string title,string key,Control c){int row=table.RowCount++;table.Controls.Add(new Label{Text=title,AutoSize=true,Margin=new Padding(3,8,8,3)},0,row);c.Width=220;table.Controls.Add(c,1,row);inputs.Add(key,c);}
        public void TextField(string label,string key,string value){Add(label,key,new TextBox{Text=value});}
        public void ReadOnlyText(string label,string key,string value){Add(label,key,new TextBox{Text=value,ReadOnly=true,Multiline=true,Height=180,ScrollBars=ScrollBars.Vertical});}
        public void Number(string label,string key,double value){TextField(label,key,value.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture));}
        public void Check(string label,string key,bool value){Add(label,key,new CheckBox{Checked=value});}
        public void Choice(string label,string key,System.Collections.Generic.Dictionary<string,string> options,string value)
        {
            // Unbound items retain selection before the modal form creates its BindingContext.
            // DataSource/SelectedValue set before parenting can reset to the first item on show.
            var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,DisplayMember="Value",ValueMember="Key",AutoCompleteMode=AutoCompleteMode.SuggestAppend,AutoCompleteSource=AutoCompleteSource.ListItems};
            c.Items.AddRange(options.Select(pair=>(object)pair).ToArray());
            c.DropDownWidth=Math.Min(1000,Math.Max(220,options.Values.Select(v=>TextRenderer.MeasureText(v,c.Font).Width+30).DefaultIfEmpty(220).Max()));
            var keys=options.Keys.ToList();
            c.SelectedIndex=keys.Contains(value)?keys.IndexOf(value):(keys.Count==0?-1:0);
            Add(label,key,c);
        }
        public void EnabledField(string key,bool enabled){inputs[key].Enabled=enabled;}
        public void Changed(string key,Action action)
        {
            if(inputs[key] is ComboBox choice)choice.SelectedIndexChanged+=(s,e)=>action();
            else if(inputs[key] is CheckBox cb)cb.CheckedChanged+=(s,e)=>action();
            else inputs[key].TextChanged+=(s,e)=>action();
        }
        public void Set(string key,string value){inputs[key].Text=value??"";}
        public string Get(string key){return inputs[key] is ComboBox c?((KeyValuePair<string,string>)c.SelectedItem).Key:inputs[key].Text;}
        public bool Checked(string key){return ((CheckBox)inputs[key]).Checked;}
        public double Value(string key){double v;if(!double.TryParse(Get(key).Replace(',','.'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out v)||double.IsNaN(v)||double.IsInfinity(v))throw new InvalidOperationException("Введите число: "+key);return v;}
    }
}
