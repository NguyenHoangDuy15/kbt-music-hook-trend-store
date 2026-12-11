namespace TrendHub.Domain;

// Các enum được lưu xuống DB dạng CHUỖI (vd "Weekly"), không phải số,
// để mở Metabase/psql là đọc hiểu ngay và thêm giá trị mới không làm lệch dữ liệu cũ.

/// <summary>Ai kích hoạt một lần lấy dữ liệu.</summary>
public enum IngestTrigger { Weekly, Manual, Pilot }

public enum IngestStatus { Running, Succeeded, Failed, Skipped }

/// <summary>Loại seed dùng để tìm video.</summary>
public enum SeedKind { Hashtag, Keyword, Sound }

/// <summary>Seed đến từ đâu (để đo nguồn seed nào cho video tốt nhất).</summary>
public enum SeedSource { Manual, Trends, Snowball, HotSound, Discovery }

/// <summary>Bảng xếp hạng nhạc TikTok US.</summary>
public enum SoundChart { Top50, Viral50 }

/// <summary>Mức tin cậy "đây là video thị trường US".</summary>
public enum UsConfidence { Low, Medium, High }

public enum MediaKind { Mp4, Audio, Frame, Cover }

/// <summary>Metadata = chỉ caption/hashtag/ảnh bìa; Full = có MP4, khung hình, transcript.</summary>
public enum AnalysisDepth { Metadata, Full }

public enum StyleEntryKind { Hook, Format, Pacing, SoundPairing }
