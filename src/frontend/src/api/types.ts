export interface EmployeeLoginRequest {
  userName: string;
  password: string;
}

export interface EmployeeResponse {
  id: string;
  displayName: string;
  roles: string[];
}

export interface EmployeeLoginResponse {
  accessToken: string;
  expiresAt: string;
  user: EmployeeResponse;
}
