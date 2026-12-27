export const environment = {
  apiUrl: 'http://localhost:5193/api',
  // Microservice xác thực (StockAI.Auth)
  authUrl: 'http://localhost:5100/api',
  // Microfrontend: tên → remoteEntry.json (frontend-auth chạy ng serve cổng 4201)
  remotes: { auth: 'http://localhost:4201/remoteEntry.json' } as Record<string, string>,
};
