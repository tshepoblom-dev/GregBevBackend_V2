namespace Gregbev.Domain.Enums;

public enum UserRole        { SuperAdmin = 0, Manager = 1, Inspector = 2, Technician = 3, ClientRep = 4 }
public enum TemplateCategory{ EotCrane = 0, Scaffold = 1, Lifeline = 2, WorkAtHeight = 3, ChainBlock = 4, LeverHoist = 5, OverheadCrane = 6, Custom = 99 }
public enum TemplateStatus  { Draft = 0, Active = 1, Archived = 2 }
public enum FieldType       { Text = 0, Number = 1, YesNoNA = 2, Date = 3, DateTime = 4, Signature = 5, Photo = 6, GPS = 7, Measurement = 8, Header = 9, DefectText = 10, Checkbox = 11, Dropdown = 12, MeasurementPair = 13 }
public enum InspectionStatus{ Draft = 0, InProgress = 1, PendingReview = 2, Approved = 3, Rejected = 4, CertificateIssued = 5 }
public enum InspectionOutcome{ NotDetermined = 0, Safe = 1, NotSafe = 2, ConditionallySafe = 3 }
public enum AssetType       { EotCrane = 0, OverheadCrane = 1, Scaffold = 2, Lifeline = 3, ChainBlock = 4, LeverHoist = 5, Other = 99 }
public enum SyncOperation   { Create = 0, Update = 1, Delete = 2 }
public enum RevisionTrigger { Created = 0, FieldEdited = 1, Submitted = 2, Approved = 3, Rejected = 4, ReopenedForEdit = 5, CertificateIssued = 6, SyncPush = 7, AdminOverride = 8 }
