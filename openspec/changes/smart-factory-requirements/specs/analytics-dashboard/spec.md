## ADDED Requirements

### Requirement: Incident Volume Analytics
The Analytics Dashboard SHALL display real-time counts of open incidents, closures per day, and average resolution time.

#### Scenario: Manager views incident trends
- **WHEN** a manager opens the Analytics Dashboard
- **THEN** the system SHALL display a chart showing the trend of incident closure rates over the last 30 days.

### Requirement: Departmental Filtering
The dashboard MUST allow filtering data by factory section or department.

#### Scenario: Manager filters by Sewing Line A
- **WHEN** a manager selects "Sewing Line A" from the department filter
- **THEN** the system SHALL update the dashboard visualizations to show data only for incidents reported in that section.
