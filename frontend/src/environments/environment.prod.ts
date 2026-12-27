// Bản build production (GitHub Pages). __API_URL__ được GitHub Actions thay bằng biến repo API_URL,
// vd https://stockai-api.onrender.com/api
export const environment = {
  apiUrl: '__API_URL__',
  authUrl: '__API_URL__',
  remotes: { auth: 'auth/remoteEntry.json' } as Record<string, string>,
};
