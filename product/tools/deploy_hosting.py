import os
import hashlib
import json
import requests
from google.oauth2 import service_account
from google.auth.transport.requests import AuthorizedSession

PROJECT_ID = "mse-apex"
SITE_ID = "mse-apex"
SA_KEY_PATH = "C:\\APEX\\secrets\\telemetry\\mse-apex-firebase-adminsdk-fbsvc-5811a6ee9b.json"
APP_DIR = "C:\\APEX\\product\\source\\applications\\TelegramMiniApp"

def main():
    print("Starting Firebase Hosting deployment...")
    
    # 1. Authenticate using Service Account
    print("Authenticating...")
    creds = service_account.Credentials.from_service_account_file(
        SA_KEY_PATH,
        scopes=["https://www.googleapis.com/auth/cloud-platform"]
    )
    session = AuthorizedSession(creds)
    
    # 2. Prepare files and calculate SHA-256 hashes of gzipped contents
    import gzip
    print("Preparing files...")
    files = {}
    file_bytes_map = {}
    for filename in os.listdir(APP_DIR):
        filepath = os.path.join(APP_DIR, filename)
        if os.path.isfile(filepath):
            with open(filepath, 'rb') as f:
                content = f.read()
            # Compress first, then hash the compressed content
            gzipped_content = gzip.compress(content)
            sha256 = hashlib.sha256(gzipped_content).hexdigest()
            # Firebase Hosting paths must start with a slash
            path = f"/{filename}"
            files[path] = sha256
            file_bytes_map[sha256] = gzipped_content
            print(f"  {path}: {sha256}")
            
    # 3. Create a new version
    print("Creating new version...")
    version_url = f"https://firebasehosting.googleapis.com/v1beta1/sites/{SITE_ID}/versions"
    version_config = {
        "config": {
            "headers": [
                {
                    "glob": "**",
                    "headers": {
                        "Cache-Control": "no-cache, no-store, must-revalidate, max-age=0",
                        "Pragma": "no-cache",
                        "Expires": "0"
                    }
                }
            ]
        }
    }
    response = session.post(version_url, json=version_config)
    if response.status_code != 200:
        print(f"Error creating version: {response.status_code} - {response.text}")
        return
        
    version_data = response.json()
    version_name = version_data["name"]
    print(f"Version created response: {json.dumps(version_data, indent=2)}")
    print(f"Version created: {version_name}")
    
    # 4. Populate files to the version
    print("Populating files...")
    populate_url = f"https://firebasehosting.googleapis.com/v1beta1/{version_name}:populateFiles"
    populate_payload = {
        "files": files
    }
    response = session.post(populate_url, json=populate_payload)
    if response.status_code != 200:
        print(f"Error populating files: {response.status_code} - {response.text}")
        return
        
    populate_data = response.json()
    print(f"Populate files response: {json.dumps(populate_data, indent=2)}")
    upload_url = populate_data.get("uploadUrl")
    required_hashes = populate_data.get("uploadRequiredHashes", [])
    print(f"Required uploads: {len(required_hashes)} files")
    
    # 5. Upload required files
    for sha in required_hashes:
        gzipped_content = file_bytes_map[sha]
        print(f"Uploading file with hash {sha}...")
        file_upload_url = f"{upload_url}/{sha}"
        
        # Use requests raw post
        # Google expects octet-stream for binary uploads
        upload_response = session.post(
            file_upload_url,
            data=gzipped_content,
            headers={"Content-Type": "application/octet-stream"}
        )
        if upload_response.status_code != 200:
            print(f"Error uploading file {sha}: {upload_response.status_code} - {upload_response.text}")
            return
        print(f"Uploaded {sha} successfully.")
        
    # 6. Finalize the version
    print("Finalizing version...")
    finalize_url = f"https://firebasehosting.googleapis.com/v1beta1/{version_name}?updateMask=status"
    finalize_payload = {
        "status": "FINALIZED"
    }
    # PATCH call
    response = session.patch(finalize_url, json=finalize_payload)
    if response.status_code != 200:
        print(f"Error finalizing version: {response.status_code} - {response.text}")
        return
    print("Version finalized.")
    
    # 7. Create a release for the version
    print("Creating release...")
    release_url = f"https://firebasehosting.googleapis.com/v1beta1/sites/{SITE_ID}/releases?versionName={version_name}"
    release_payload = {
        "message": "APEX Automated Mini App deploy"
    }
    response = session.post(release_url, json=release_payload)
    if response.status_code != 200:
        print(f"Error creating release: {response.status_code} - {response.text}")
        return
    print(f"Release created successfully! Mini App is live at https://{SITE_ID}.web.app/")

if __name__ == '__main__':
    main()
