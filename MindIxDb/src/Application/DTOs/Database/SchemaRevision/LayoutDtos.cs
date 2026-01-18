public class ViewportDto
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Zoom { get; set; }
}

public class NodePosDto
{
    public long TableId { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
}

public class LayoutDto
{
    public ViewportDto Viewport { get; set; }
    public IReadOnlyList<NodePosDto> Nodes { get; set; }
}

public class UpsertLayoutReqDto
{
    public ViewportDto Viewport { get; set; }
    public IReadOnlyList<NodePosDto> Nodes { get; set; }
}
