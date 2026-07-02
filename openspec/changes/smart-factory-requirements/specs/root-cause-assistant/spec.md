## ADDED Requirements

### Requirement: AI Root Cause Analysis Suggestions
The system SHALL suggest possible root causes to the supervisor based on the incident type, description, and factory history.

#### Scenario: AI suggests root cause for electrical issue
- **WHEN** a supervisor opens the AI assistant for an incident involving machine smoking
- **THEN** the system SHALL suggest "Electrical Short Circuit" or "Overheating due to lack of lubrication" as probable root causes.

### Requirement: AI Investigation Checklist
The system MUST generate a customized investigation checklist for the supervisor based on the recommended root cause.

#### Scenario: AI creates investigation checklist
- **WHEN** the suggested root cause is "Electrical Short Circuit"
- **THEN** the system SHALL generate a checklist including: "Verify power supply stability", "Inspect wiring insulation", and "Check circuit breaker status".
