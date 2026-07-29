namespace NovelVerse.Domain.Enums;

public enum EngagementTargetType { Story, Episode }
public enum EngagementViewerKind { Authenticated, Anonymous }
public enum EngagementActivityType { Heartbeat, Progress, Completion, End }
public enum EngagementSuppressionReason { None, Duplicate, StaleTab, HiddenOrUnavailable, Expired }
