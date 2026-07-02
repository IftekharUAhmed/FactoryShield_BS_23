## ADDED Requirements

### Requirement: High Severity Escalation
The system SHALL automatically escalate incidents with "High" severity to the Manager if they remain in "Open" status for more than 4 hours without an investigation being started.

#### Scenario: Automatic escalation of unattended high severity incident
- **WHEN** a "High" severity incident remains "Open" for 4 hours and 1 minute
- **THEN** the system SHALL send an automated notification to the Factory Manager.

### Requirement: Overdue Action Flagging
The system MUST flag corrective actions that have passed their due date without reaching 100% completion.

#### Scenario: Flagging an overdue action
- **WHEN** a corrective action's due date is "2026-06-20" and the current date becomes "2026-06-21" while completion is "90%"
- **THEN** the system SHALL mark the action as "Overdue" and highlight it in red on the dashboard.
