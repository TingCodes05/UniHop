namespace UniHop.Models;
public class SelectChoice(string value, string label)
{
    public string Value { get; set; } = value;
    public string Label { get; set; } = label;
}
public class FieldVm
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "text";
    public string Value { get; set; } = "";
    public bool Required { get; set; }
    public string Help { get; set; } = "";
    public List<SelectChoice> Options { get; set; } = [];
}
public class RowVm
{
    public int Id { get; set; }
    public bool AllowEdit { get; set; } = true;
    public bool AllowDelete { get; set; } = true;
    public bool CanRecordPayment { get; set; }
    public bool CanMarkPaid { get; set; }
    public bool CanComplete { get; set; }
    public bool CanRedeem { get; set; }
    public string ActionHint { get; set; } = "";
    public List<string> Cells { get; set; } = [];
}
public class ModuleVm
{
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public List<string> Headers { get; set; } = [];
    public List<RowVm> Rows { get; set; } = [];
    public bool CanCreate { get; set; }
    public bool CanManage { get; set; }
}
public class ModuleFormVm
{
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public int? Id { get; set; }
    public string Error { get; set; } = "";
    public bool Readonly { get; set; }
    public List<FieldVm> Fields { get; set; } = [];
}
