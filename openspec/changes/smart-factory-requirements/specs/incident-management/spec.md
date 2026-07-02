## ADDED Requirements

### Requirement: Digital Incident Reporting
The system SHALL allow workers to report a factory incident by providing a description, uploading an optional image, selecting a category, a severity level, and tagging the factory section.

#### Scenario: Worker reports an incident successfully
- **WHEN** a worker submits an incident report with a description, an image of a machine breakdown, category "Machine Breakdown", severity "High", and section "Sewing Line A"
- **THEN** the system SHALL create a new incident in "Open" status and assign it a unique tracking ID.

### Requirement: Role-Based Incident Tracking Workflow
The system MUST track the status of an incident through a predefined workflow: Open -> In Investigation -> Action Pending -> Closed.

#### Scenario: Supervisor begins incident investigation
- **WHEN** a supervisor selects an "Open" incident and clicks "Start Investigation"
- **THEN** the system SHALL change the incident status to "In Investigation".
