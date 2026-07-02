## ADDED Requirements

### Requirement: AI Corrective Action Generation
The system SHALL propose a list of immediate corrective actions and long-term preventive actions for a given incident and root cause.

#### Scenario: AI generates corrective actions for machine failure
- **WHEN** an incident is categorized as "Machine Breakdown" with root cause "Overheating"
- **THEN** the system SHALL propose an immediate action: "Replace faulty cooling fan" and a long-term preventive action: "Add cooling system checks to weekly preventive maintenance schedule".
