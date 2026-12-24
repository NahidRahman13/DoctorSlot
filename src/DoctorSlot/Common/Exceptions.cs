namespace DoctorSlot.Common;

/// <summary>404. Also used when the record exists but belongs to somebody else.</summary>
public class NotFoundException(string message) : Exception(message);

/// <summary>400. The request breaks a rule, whatever the state of the calendar.</summary>
public class BusinessRuleException(string message) : Exception(message);

/// <summary>409. The request was fine, but the calendar has changed.</summary>
public class ConflictException(string message) : Exception(message);
