### Data Model

- **Message**:
  - id: string
  - content: string
  - timestamp: DateTime
  - category: string
  - priority: string
  - department: string

- **Event**:
  - id: string
  - messageId: string
  - type: string
  - timestamp: DateTime
  - payload: object

- **Department**:
  - id: string
  - name: string
  - description: string

- **MessageStatus**:
  - id: string
  - status: string
  - description: string