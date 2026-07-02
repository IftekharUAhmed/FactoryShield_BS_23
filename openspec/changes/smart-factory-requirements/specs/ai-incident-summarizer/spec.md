## ADDED Requirements

### Requirement: AI Incident Description Summarization
The system SHALL process unstructured incident descriptions provided by workers and generate a clean, standardized summary.

#### Scenario: AI summarizes unstructured text
- **WHEN** a worker enters an incident description: "machine on line 3 started smoking and then stopped completely, we can't do any work"
- **THEN** the system SHALL suggest a summary: "Machine breakdown on Line 3 leading to full line stoppage."

### Requirement: AI Category and Severity Recommendation
The system MUST recommend an incident category and severity level based on the incident text.

#### Scenario: AI recommends high severity for line stoppage
- **WHEN** a worker enters text indicating a line stoppage
- **THEN** the system SHALL suggest the category "Machine Breakdown" and severity level "High".
