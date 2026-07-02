## ADDED Requirements

### Requirement: Linking Corrective Actions to Incidents
The system SHALL allow supervisors to create corrective actions linked to a specific incident. Each action MUST have an owner, a due date, and a description.

#### Scenario: Supervisor assigns a corrective action
- **WHEN** a supervisor creates a corrective action for a machine breakdown incident, assigning it to a maintenance technician with a due date of "2026-06-25"
- **THEN** the system SHALL link the action to the incident and notify the technician.

### Requirement: Completion Tracking
Corrective actions MUST support tracking completion percentage (0-100%).

#### Scenario: Technician updates action progress
- **WHEN** a technician updates a corrective action progress to "50%"
- **THEN** the system SHALL reflect the updated progress in the incident's action list.
