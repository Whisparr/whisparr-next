import React from 'react';
import { Navigate, useSearchParams } from 'react-router-dom';
import StudioIndex from 'Studio/Index/StudioIndex';

function NetworkIndex() {
  const [searchParams] = useSearchParams();
  const network = searchParams.get('name');

  if (!network) {
    return <Navigate to="/studios" replace={true} />;
  }

  return <StudioIndex network={network} />;
}

export default NetworkIndex;
