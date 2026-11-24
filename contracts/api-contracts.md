### API Contracts

- **Publish Message**
  - Endpoint: POST /api/messages
  - Request Body: {
    "content": string,
    "timestamp": DateTime
  }
  - Response: {
    "id": string,
    "status": string,
    "messageId": string
  }

- **Get Message**
  - Endpoint: GET /api/messages/{id}
  - Response: {
    "id": string,
    "content": string,
    "timestamp": DateTime,
    "category": string,
    "priority": string,
    "department": string,
    "status": string
  }

- **Subscribe to Messages**
  - Endpoint: GET /api/messages/subscribe
  - Description: Server-sent events stream for new messages
  - Event Types:
    - MESSAGE_PUBLISHED
    - MESSAGE_PROCESSED
    - MESSAGE_FAILED