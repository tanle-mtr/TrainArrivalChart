namespace TrainArrivalChart;

public class TrainItem
{
    public string Number { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Terminal { get; set; } = "";
    /// <summary>计划到达时间（HH:mm 字符串，未设置或始发为 null）</summary>
    public string? Arrival { get; set; }
    /// <summary>计划发车时间（HH:mm 字符串，未设置或终到为 null）</summary>
    public string? Departure { get; set; }
    /// <summary>晚点分钟数（正数为晚点，负数为早点，0 为正点或未公布）</summary>
    public int DelayMinutes { get; set; }
    public bool DelayKnown { get; set; }
    public string? WaitingRoom { get; set; }
    public List<string> TicketChecks { get; set; } = [];
    public string? TrainStyle { get; set; }
    public string? Platform { get; set; }
    /// <summary>车底始发日期 yyyyMMdd，仅用于详情查询，不展示</summary>
    public string? StartTrainDate { get; set; }
    public string Kind => Arrival == null ? "始发" : (Departure == null ? "终到" : "过路");
}

public class ChartDataSnapshot
{
    public string StationName { get; set; } = "";
    public string StationOfficialName { get; set; } = "";
    public string Telecode { get; set; } = "";
    public string Date { get; set; } = "";
    public string GeneratedAt { get; set; } = "";
    public List<TrainItem> Trains { get; set; } = [];
}

public class FetchProgress
{
    public int Done { get; set; }
    public int Total { get; set; }
    public string Message { get; set; } = "";
}
