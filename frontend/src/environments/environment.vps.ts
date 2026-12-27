// Bản build cho VPS: web, API và auth cùng một domain. Nginx chuyển /api/auth sang service auth, /api sang API chính,
// microfrontend auth nằm ở /auth/.
export const environment = {
  apiUrl: '/api',
  authUrl: '/api',
  remotes: { auth: '/auth/remoteEntry.json' } as Record<string, string>,
};
